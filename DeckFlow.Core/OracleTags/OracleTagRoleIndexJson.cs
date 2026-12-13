using System.Text.Json;

namespace DeckFlow.Core.OracleTags;

/// <summary>Serializes and loads versioned oracle tag role indexes.</summary>
public static class OracleTagRoleIndexJson
{
    /// <summary>Serializes an index with ordinal oracle identifiers and LF line endings.</summary>
    public static string Serialize(OracleTagRoleIndex index)
    {
        var roles = new SortedDictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (id, assigned) in index.Roles)
        {
            roles.Add(id.ToString("D"), assigned);
        }

        var json = JsonSerializer.Serialize(new
        {
            formatVersion = index.FormatVersion,
            generated = index.Generated,
            sourceUpdatedAt = index.SourceUpdatedAt,
            mapVersion = index.MapVersion,
            roles
        }, new JsonSerializerOptions { WriteIndented = true, NewLine = "\n" });
        return json + "\n";
    }

    /// <summary>Loads an index, distinguishing invalid data from unsupported versions.</summary>
    public static OracleTagRoleIndexLoadStatus TryDeserialize(string json, out OracleTagRoleIndex? index)
    {
        index = null;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var version = root.GetProperty("formatVersion").GetInt32();
            if (version != OracleTagRoleIndex.CurrentFormatVersion)
            {
                return OracleTagRoleIndexLoadStatus.IncompatibleVersion;
            }

            var roles = new Dictionary<Guid, IReadOnlyList<string>>();
            foreach (var property in root.GetProperty("roles").EnumerateObject())
            {
                var assigned = property.Value.EnumerateArray().Select(RequiredString).ToArray();
                if (assigned.Length == 0 || !roles.TryAdd(Guid.ParseExact(property.Name, "D"), assigned))
                {
                    return OracleTagRoleIndexLoadStatus.Corrupt;
                }
            }

            index = new OracleTagRoleIndex(
                version,
                RequiredString(root.GetProperty("generated")),
                RequiredString(root.GetProperty("sourceUpdatedAt")),
                root.GetProperty("mapVersion").GetInt32(),
                roles);
            return OracleTagRoleIndexLoadStatus.Loaded;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or ArgumentException)
        {
            return OracleTagRoleIndexLoadStatus.Corrupt;
        }
    }

    private static string RequiredString(JsonElement element) =>
        element.GetString() ?? throw new JsonException("Expected a non-null string.");
}
