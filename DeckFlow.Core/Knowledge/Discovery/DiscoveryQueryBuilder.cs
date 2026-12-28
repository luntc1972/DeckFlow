using System.Collections.ObjectModel;
using System.Globalization;
using DeckFlow.Core.Commander;
using DeckFlow.Core.CutLab;

namespace DeckFlow.Core.Knowledge.Discovery;

/// <summary>Builds Scryfall queries from validated discovery filters.</summary>
public static class DiscoveryQueryBuilder
{
    /// <summary>Role keys with corresponding Scryfall oracle-tag clauses.</summary>
    public static IReadOnlyDictionary<string, string> RoleTags { get; } =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>
        {
            [CutLabRoleKeys.Ramp] = "otag:ramp",
            [CutLabRoleKeys.Draw] = "otag:draw",
            [CutLabRoleKeys.InteractionTargeted] = "(otag:removal or otag:counterspell)",
            [CutLabRoleKeys.InteractionMass] = "otag:board-wipe",
            [CutLabRoleKeys.Tutor] = "otag:tutor",
            [CutLabRoleKeys.Recursion] = "otag:recursion"
        });

    /// <summary>Formats oracle-tag evidence while preserving alternative query clauses.</summary>
    public static string? EvidenceTag(string role)
        => RoleTags.TryGetValue(role, out var tag)
            ? "scryfall-otag:" + tag.Replace("otag:", "", StringComparison.Ordinal)
            : null;

    /// <summary>Builds the legality and color clauses for the Commander card pool.</summary>
    public static string CommanderPoolClauses(IReadOnlyCollection<string> colorIdentity, CommanderBanRuleset banRuleset)
    {
        var overrides = banRuleset.UnbanOverrides.Keys;
        var commanderClause = banRuleset.UnbanOverrides.Count == 0
            ? "legal:commander"
            : $"(legal:commander or {string.Join(" or ", overrides.Select(ExactNameClause))})";
        var colorClause = colorIdentity.Count == 0 ? "id:c" : $"id<={string.Concat(colorIdentity).ToLowerInvariant()}";
        return $"{commanderClause} -is:extra game:paper {colorClause}";
    }

    /// <summary>Builds the search query with the supplied Commander ban ruleset.</summary>
    public static string Build(DiscoveryQuery query, CommanderBanRuleset banRuleset)
    {
        var clauses = new List<string> { CommanderPoolClauses(query.ColorIdentity, banRuleset) };

        if (query.MinManaValue is double min)
        {
            clauses.Add("mv>=" + min.ToString(CultureInfo.InvariantCulture));
        }

        if (query.MaxManaValue is double max)
        {
            clauses.Add("mv<=" + max.ToString(CultureInfo.InvariantCulture));
        }

        if (query.TypeLine is not null)
        {
            if (!DiscoveryFilterValidation.IsValidTypeLine(query.TypeLine))
            {
                throw new ArgumentException("Invalid type line.", nameof(query));
            }

            clauses.Add("t:" + query.TypeLine);
        }

        if (!query.IncludesLands)
        {
            clauses.Add("(-t:land or is:mdfc or is:transform)");
        }

        if (query.OracleText is not null)
        {
            if (!DiscoveryFilterValidation.IsValidOracleText(query.OracleText))
            {
                throw new ArgumentException("Invalid oracle text.", nameof(query));
            }

            clauses.Add($"o:\"{query.OracleText}\"");
        }

        if (query.RoleKey is not null && RoleTags.TryGetValue(query.RoleKey, out var roleTag))
        {
            clauses.Add(roleTag);
        }

        return string.Join(" ", clauses);
    }

    private static string ExactNameClause(string name)
    {
        var escaped = name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        return $"!\"{escaped}\"";
    }
}
