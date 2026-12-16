using System.Text;

namespace DeckFlow.CLI.CategoryKnowledgeApi;

/// <summary>Reads category API configuration with a private file fallback for the owner key.</summary>
public sealed class CategoryKnowledgeApiEnvironment
{
    /// <summary>Environment variable holding the path to a UTF-8 file containing the owner key.</summary>
    public const string KeyFileEnvVar = "DECKFLOW_AGENT_API_KEY_FILE";

    private const int MaxKeyFileBytes = 4096;
    private static readonly Encoding KeyFileEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly Func<string, string?> _getEnvironment;
    private readonly Func<string, Stream?>? _openKeyFile;

    /// <summary>Creates a reader over an environment lookup and an optional key file opener.</summary>
    public CategoryKnowledgeApiEnvironment(Func<string, string?> getEnvironment, Func<string, Stream?>? openKeyFile = null)
    {
        ArgumentNullException.ThrowIfNull(getEnvironment);
        _getEnvironment = getEnvironment;
        _openKeyFile = openKeyFile;
    }

    /// <summary>Reads an environment variable, resolving the effective key when asked for the owner key.</summary>
    /// <exception cref="InvalidOperationException">The configured key file could not provide a key.</exception>
    public string? GetVariable(string name)
    {
        var value = _getEnvironment(name);
        if (name != CategoryKnowledgeApiClientOptions.KeyEnvVar)
        {
            return value;
        }

        if (!string.IsNullOrWhiteSpace(value))
        {
            return value.Trim();
        }

        var path = _getEnvironment(KeyFileEnvVar);
        return string.IsNullOrWhiteSpace(path) ? null : ReadKeyFile(path);
    }

    private string ReadKeyFile(string path)
    {
        try
        {
            using var file = _openKeyFile is null ? File.OpenRead(path) : _openKeyFile(path);
            Span<byte> buffer = stackalloc byte[MaxKeyFileBytes + 1];
            var count = file?.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false) ?? 0;
            if (count is > 0 and <= MaxKeyFileBytes)
            {
                var bytes = buffer[..count];
                if (bytes.StartsWith(Encoding.UTF8.Preamble))
                {
                    bytes = bytes[Encoding.UTF8.Preamble.Length..];
                }

                var key = KeyFileEncoding.GetString(bytes).Trim();
                if (key.Length > 0)
                {
                    return key;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            // File system errors can include caller-controlled values. Report only the variable name.
        }

        throw new InvalidOperationException($"{KeyFileEnvVar} could not provide an API key");
    }
}
