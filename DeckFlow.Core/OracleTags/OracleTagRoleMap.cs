using System.Text.Json;

namespace DeckFlow.Core.OracleTags;

/// <summary>Curated mapping from oracle tags to roles.</summary>
/// <param name="Version">Mapping revision.</param>
/// <param name="Entries">Tag-to-role mappings.</param>
/// <param name="DenyTagIds">Tags whose direct taggings are excluded.</param>
public sealed record OracleTagRoleMap(
    int Version,
    IReadOnlyList<OracleTagRoleMapEntry> Entries,
    IReadOnlyList<Guid> DenyTagIds)
{
    /// <summary>Parses the camelCase role mapping JSON.</summary>
    public static OracleTagRoleMap Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        return new OracleTagRoleMap(
            root.GetProperty("version").GetInt32(),
            root.GetProperty("entries").EnumerateArray()
                .Select(entry => new OracleTagRoleMapEntry(
                    entry.GetProperty("tagId").GetGuid(),
                    RequiredString(entry.GetProperty("slug")),
                    RequiredString(entry.GetProperty("roleKey")),
                    entry.GetProperty("includeDescendants").GetBoolean()))
                .ToArray(),
            root.GetProperty("denyTagIds").EnumerateArray().Select(id => id.GetGuid()).ToArray());
    }

    private static string RequiredString(JsonElement element) =>
        element.GetString() ?? throw new JsonException("Expected a non-null string.");
}
