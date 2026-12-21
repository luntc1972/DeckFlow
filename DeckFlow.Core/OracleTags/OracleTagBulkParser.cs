using System.IO.Compression;
using System.Text.Json;

namespace DeckFlow.Core.OracleTags;

/// <summary>Parses the oracle-tag JSON Lines bulk format.</summary>
public static class OracleTagBulkParser
{
    /// <summary>Reads tags from a JSON Lines reader, leaving the reader open.</summary>
    /// <exception cref="FormatException">A nonblank line is malformed.</exception>
    public static IReadOnlyList<OracleTag> Parse(TextReader reader)
    {
        var tags = new List<OracleTag>();
        var lineNumber = 0;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                tags.Add(new OracleTag(
                    root.GetProperty("id").GetGuid(),
                    RequiredString(root.GetProperty("slug")),
                    ReadIds(root.GetProperty("parent_ids")),
                    ReadIds(root.GetProperty("child_ids")),
                    root.GetProperty("taggings").EnumerateArray()
                        .Select(t => new OracleTagging(t.GetProperty("oracle_id").GetGuid(), RequiredString(t.GetProperty("weight"))))
                        .ToArray())
                {
                    Label = root.TryGetProperty("label", out var label) ? label.GetString() : null,
                });
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
            {
                throw new FormatException($"Malformed oracle tag at line {lineNumber}.", ex);
            }
        }

        return tags.AsReadOnly();
    }

    /// <summary>Decompresses and parses a gzip-compressed JSON Lines file.</summary>
    public static IReadOnlyList<OracleTag> ParseGzipFile(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            using var reader = new StreamReader(gzip);
            return Parse(reader);
        }
        catch (InvalidDataException exception)
        {
            throw new FormatException($"Invalid gzip payload in {path}. Refresh the cache and retry.", exception);
        }
    }

    private static Guid[] ReadIds(JsonElement element) =>
        element.ValueKind == JsonValueKind.Null ? [] : element.EnumerateArray().Select(id => id.GetGuid()).ToArray();

    private static string RequiredString(JsonElement element) =>
        element.GetString() ?? throw new FormatException("Expected a non-null string.");
}
