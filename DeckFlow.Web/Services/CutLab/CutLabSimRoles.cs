using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Models.CutLab;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Final Cut Lab roles and their cache identity for a simulator run.</summary>
/// <param name="RolesByNormalizedName">Final role keys indexed by normalized card name.</param>
/// <param name="Fingerprint">Lowercase SHA-256 of the canonical card names and roles.</param>
/// <param name="Degraded">Whether analysis lacked classification data or could not resolve any card.</param>
public sealed record CutLabSimRoles(
    IReadOnlyDictionary<string, IReadOnlyList<string>> RolesByNormalizedName,
    string Fingerprint,
    bool Degraded)
{
    /// <summary>Captures the final roles and data availability of an analysis context.</summary>
    public static CutLabSimRoles From(CutLabAnalysisContext context)
    {
        var roles = CutLabCardNames.ToLastWinsDictionary(
            context.RolesByCardName,
            entry => entry.Key,
            entry => (IReadOnlyList<string>)Array.AsReadOnly(entry.Value.ToArray()))
            .ToFrozenDictionary(CutLabCardNames.Comparer);

        string canonicalRoles = string.Join('\n', roles.OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .Select(entry => entry.Key + "=" + string.Join(',', entry.Value.Order(StringComparer.Ordinal))));
        string fingerprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRoles)));
        bool degraded = !context.Classification.ComboDataAvailable
            || !context.Classification.CategoryDataAvailable
            || context.UnresolvedCardNames.Count > 0;

        return new CutLabSimRoles(roles, fingerprint, degraded);
    }

    /// <summary>Returns the role keys for a card, or null if the analysis has no entry for it.</summary>
    public IReadOnlyList<string>? RolesFor(string cardName) =>
        RolesByNormalizedName.GetValueOrDefault(CutLabCardNames.Normalize(cardName));

    /// <summary>Computes the full-pool baseline stamp for a complete role context and effective simulation settings.</summary>
    public string BaselineStampFor(
        IReadOnlyList<CutLabPoolCard> pool,
        IEnumerable<string> commanderNames,
        ManabaseMode mode,
        CutLabGoalSettings goals)
    {
        byte[] inputs = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Fingerprint,
            Commanders = commanderNames.Select(CutLabCardNames.Normalize).Order(StringComparer.Ordinal),
            Pool = pool.Select(card => FormattableString.Invariant(
                $"{CutLabCardNames.Normalize(card.Name)}×{card.Quantity}")).Order(StringComparer.Ordinal),
            Mode = mode,
            goals.CommanderByTurn,
            goals.EngineByTurn,
            goals.RepresentativeLineByTurn,
        });

        return "final-roles:v1:" + Convert.ToHexStringLower(SHA256.HashData(inputs));
    }
}
