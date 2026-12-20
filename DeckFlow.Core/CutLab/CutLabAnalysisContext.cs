using System.Collections.Frozen;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.CutLab;

/// <summary>Shared Cut Lab analysis context used by intake and decision flows.</summary>
/// <param name="AnalyzedCards">Analyzed pool cards with resolved roles and categories.</param>
/// <param name="RolesByCardName">Per-card roles keyed by card name.</param>
/// <param name="RoleCounts">Role counts weighted by card quantity.</param>
/// <param name="CommanderManaValue">Maximum mana value among resolved commander cards.</param>
/// <param name="Mode">Resolved structural-analysis mode.</param>
/// <param name="Classification">Combo and category inputs for structural findings.</param>
/// <param name="ResolvedCards">Resolved card payload reused by downstream Cut Lab flows.</param>
public sealed record CutLabAnalysisContext(
    IReadOnlyList<CutLabAnalyzedCard> AnalyzedCards,
    IReadOnlyDictionary<string, IReadOnlyList<string>> RolesByCardName,
    IReadOnlyDictionary<string, int> RoleCounts,
    double CommanderManaValue,
    ManabaseMode Mode,
    CutLabClassificationContext Classification,
    IReadOnlyList<ScryfallCardData> ResolvedCards)
{
    /// <summary>Normalized names of pool entries that could not be resolved to card data.</summary>
    public IReadOnlySet<string> UnresolvedCardNames { get; init; } = FrozenSet<string>.Empty;

    /// <summary>Oracle names keyed by normalized request names that differ from them.</summary>
    public IReadOnlyDictionary<string, string> OracleNamesByRequest { get; init; } = FrozenDictionary<string, string>.Empty;

    /// <summary>Commander trigger families activated for this deck.</summary>
    public IReadOnlyList<string> ActiveTriggerFamilies { get; init; } = [];

    /// <summary>Effective oracle tag roles keyed by card name, excluding cards without tag-sourced roles.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> TagSourcedRolesByCardName { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
}
