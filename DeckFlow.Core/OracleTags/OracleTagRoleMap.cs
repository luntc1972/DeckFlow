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
    /// <summary>Card-specific changes applied after all tag mappings.</summary>
    public IReadOnlyList<OracleTagRoleOverride> RoleOverrides { get; init; } = [];

    /// <summary>Card-data filters applied in order before role overrides.</summary>
    public IReadOnlyList<OracleTagRoleFilter> RoleFilters { get; init; } = [];

    /// <summary>Roles covered by tag entries or explicit additions.</summary>
    public IReadOnlyList<string> GetMappedRoles() =>
        Entries.Select(entry => entry.RoleKey).Concat(RoleOverrides.SelectMany(item => item.Add))
            .Distinct(StringComparer.Ordinal).ToArray();

    /// <summary>Parses the camelCase role mapping JSON.</summary>
    public static OracleTagRoleMap Parse(string json)
    {
        try
        {
            return ParseDocument(json);
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException
            or InvalidOperationException or FormatException or ArgumentException)
        {
            throw new OracleTagMapException($"Invalid oracle tag role map: {exception.Message}", exception);
        }
    }

    private static OracleTagRoleMap ParseDocument(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var version = root.GetProperty("version").GetInt32();
        if (version < 1)
        {
            throw new FormatException("The map version must be positive.");
        }

        return new OracleTagRoleMap(
            version,
            root.GetProperty("entries").EnumerateArray()
                .Select(entry => new OracleTagRoleMapEntry(
                    entry.GetProperty("tagId").GetGuid(),
                    RequiredString(entry.GetProperty("slug")),
                    RequiredString(entry.GetProperty("roleKey")),
                    entry.GetProperty("includeDescendants").GetBoolean())
                {
                    ExcludeTagIds = entry.TryGetProperty("excludeTagIds", out var exclusions)
                        ? ReadIds(exclusions) : []
                })
                .ToArray(),
            ReadIds(root.GetProperty("denyTagIds")))
        {
            RoleFilters = root.TryGetProperty("roleFilters", out var filters)
                ? filters.EnumerateArray().Select(ReadFilter).ToArray() : [],
            RoleOverrides = root.TryGetProperty("roleOverrides", out var overrides)
                ? overrides.EnumerateArray().Select(item => new OracleTagRoleOverride(
                    item.GetProperty("oracleId").GetGuid(),
                    RequiredString(item.GetProperty("name")),
                    ReadRoles(item.GetProperty("add")),
                    ReadRoles(item.GetProperty("remove")),
                    RequiredString(item.GetProperty("reason")))).ToArray()
                : []
        };
    }

    private static OracleTagRoleFilter ReadFilter(JsonElement item)
    {
        var name = RequiredString(item.GetProperty("filter"));
        OracleTagRolePredicates.Get(name);
        return new OracleTagRoleFilter(
            RequiredString(item.GetProperty("roleKey")),
            name,
            item.TryGetProperty("onlyWhenSourcesWithin", out var sources) ? ReadIds(sources) : [],
            RequiredString(item.GetProperty("reason")));
    }

    private static Guid[] ReadIds(JsonElement array) =>
        array.EnumerateArray().Select(item => item.GetGuid()).ToArray();

    private static string[] ReadRoles(JsonElement array) =>
        array.EnumerateArray().Select(RequiredString).ToArray();

    private static string RequiredString(JsonElement element) =>
        element.GetString() ?? throw new JsonException("Expected a non-null string.");
}
