using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal static class AgentCommandJson
{
    private const int MaximumBytes = 256 * 1024;

    internal static readonly JsonSerializerOptions Stored = new(JsonSerializerDefaults.Web);

    internal static readonly JsonSerializerOptions Output = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly JsonSerializerOptions Draft = new(Output)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };

    internal static byte[] SerializeDraft(AgentCommandRunSpec spec)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(spec, Draft);
        if (bytes.Length > MaximumBytes)
        {
            throw new AgentCommandException("The draft run-spec exceeds the 256 KiB limit for agent init.");
        }

        return bytes;
    }

    private static readonly JsonSerializerOptions Input = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        MaxDepth = 32,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    internal static byte[] ReadFile(string path, string? inputName = null)
    {
        using var file = File.OpenRead(path);
        var bytes = new byte[MaximumBytes + 1];
        var length = file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (length > MaximumBytes)
        {
            throw AgentCommandJsonErrors.Size(inputName);
        }

        return bytes.AsSpan(0, length).ToArray();
    }

    internal static byte[] ReadPreviewFile(string? inputDir, string name, string inputName)
    {
        if (string.IsNullOrWhiteSpace(inputDir))
        {
            throw new AgentCommandException("--input requires DECKFLOW_AGENT_INPUT_DIR.");
        }

        // Why: Reject drive and separator syntax even when the CLI runs on Unix.
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || Path.IsPathRooted(name)
            || name.IndexOfAny(['/', '\\', ':']) >= 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new AgentCommandException("--input requires a plain file name.");
        }

        try
        {
            var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(inputDir));
            var path = Path.GetFullPath(Path.Combine(directory, name));

            // Why: A link inside the input directory could otherwise open a file outside it.
            if (!string.Equals(Path.GetDirectoryName(path), directory, StringComparison.Ordinal)
                || (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0
                || (File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            {
                throw new AgentCommandException("--input requires a regular file directly in DECKFLOW_AGENT_INPUT_DIR.");
            }

            return ReadFile(path, inputName);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Why: File-system exceptions can include the resolved path.
            throw new AgentCommandException("--input could not read a file in DECKFLOW_AGENT_INPUT_DIR.");
        }
    }

    internal static T Parse<T>(ReadOnlySpan<byte> bytes, string? inputName = null) where T : class
    {
        // Permit a UTF-8 BOM in user files. Budget hashes still include it.
        if (bytes.StartsWith(Encoding.UTF8.Preamble))
        {
            bytes = bytes[Encoding.UTF8.Preamble.Length..];
        }

        try
        {
            return JsonSerializer.Deserialize<T>(bytes, Input)
                ?? throw AgentCommandJsonErrors.ObjectRequired(inputName);
        }
        catch (JsonException exception) when (inputName is not null)
        {
            throw AgentCommandJsonErrors.Describe<T>(inputName, bytes, exception, Input);
        }
    }

    internal static async Task<byte[]> ReadImportBytesAsync(TextReader input, CancellationToken cancellationToken)
    {
        if (!ReferenceEquals(input, Console.In))
        {
            return await ReadUtf8Async(input, inputName: null, cancellationToken);
        }

        // Import authorization hashes the wire bytes, including any UTF-8 BOM.
        using var stream = Console.OpenStandardInput();
        var bytes = new byte[MaximumBytes + 1];
        var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken);
        if (count > MaximumBytes)
        {
            throw AgentCommandJsonErrors.Size(inputName: null);
        }

        return bytes.AsSpan(0, count).ToArray();
    }

    internal static async Task<T> ReadAsync<T>(TextReader input, string inputName,
        CancellationToken cancellationToken) where T : class =>
        Parse<T>(await ReadUtf8Async(input, inputName, cancellationToken), inputName);

    private static async Task<byte[]> ReadUtf8Async(TextReader input, string? inputName,
        CancellationToken cancellationToken)
    {
        var chars = new char[MaximumBytes + 1];
        var count = await input.ReadBlockAsync(chars.AsMemory(), cancellationToken);
        if (count > MaximumBytes || Encoding.UTF8.GetByteCount(chars.AsSpan(0, count)) > MaximumBytes)
        {
            throw AgentCommandJsonErrors.Size(inputName);
        }

        return Encoding.UTF8.GetBytes(chars, 0, count);
    }
}
