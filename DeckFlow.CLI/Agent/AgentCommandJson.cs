using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeckFlow.CLI.Agent;

internal static class AgentCommandJson
{
    private const int MaximumBytes = 256 * 1024;

    internal static readonly JsonSerializerOptions Stored = new(JsonSerializerDefaults.Web);

    internal static readonly JsonSerializerOptions Output = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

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

    internal static byte[] ReadFile(string path)
    {
        using var file = File.OpenRead(path);
        var bytes = new byte[MaximumBytes + 1];
        var length = file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (length > MaximumBytes)
        {
            throw new AgentCommandException("JSON input exceeds 256 KiB.");
        }

        return bytes.AsSpan(0, length).ToArray();
    }

    internal static T Parse<T>(ReadOnlySpan<byte> bytes) where T : class
    {
        // Permit a UTF-8 BOM in user files. Budget hashes still include it.
        if (bytes.StartsWith(Encoding.UTF8.Preamble))
        {
            bytes = bytes[Encoding.UTF8.Preamble.Length..];
        }

        return JsonSerializer.Deserialize<T>(bytes, Input)
            ?? throw new AgentCommandException("A JSON object is required.");
    }

    internal static async Task<byte[]> ReadImportBytesAsync(TextReader input, CancellationToken cancellationToken)
    {
        if (!ReferenceEquals(input, Console.In))
        {
            return await ReadUtf8Async(input, cancellationToken);
        }

        // Import authorization hashes the wire bytes, including any UTF-8 BOM.
        using var stream = Console.OpenStandardInput();
        var bytes = new byte[MaximumBytes + 1];
        var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken);
        if (count > MaximumBytes)
        {
            throw new AgentCommandException("JSON input exceeds 256 KiB.");
        }

        return bytes.AsSpan(0, count).ToArray();
    }

    internal static async Task<T> ReadAsync<T>(TextReader input, CancellationToken cancellationToken) where T : class =>
        Parse<T>(await ReadUtf8Async(input, cancellationToken));

    private static async Task<byte[]> ReadUtf8Async(TextReader input, CancellationToken cancellationToken)
    {
        var chars = new char[MaximumBytes + 1];
        var count = await input.ReadBlockAsync(chars.AsMemory(), cancellationToken);
        if (count > MaximumBytes || Encoding.UTF8.GetByteCount(chars.AsSpan(0, count)) > MaximumBytes)
        {
            throw new AgentCommandException("JSON input exceeds 256 KiB.");
        }

        return Encoding.UTF8.GetBytes(chars, 0, count);
    }
}
