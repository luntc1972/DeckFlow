using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Models;
using DeckFlow.Web.Models.CutLab;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>
/// Result of typed Cut Lab analysis. Wraps the portable <see cref="CutLabAnalysisFacts"/> with the Web-only
/// round plan, archetype suggestion and the raw inputs the page adapter projects into card text and combo
/// badge views. The page-only <c>DeckName</c>, <c>SerializedStateJson</c> and view dictionaries are filled in
/// by the Web adapter.
/// </summary>
public sealed record CutLabAnalysisResult
{
    /// <summary>Portable analysis facts shared by the page adapter and the agent projection.</summary>
    public CutLabAnalysisFacts Facts { get; init; } = new();

    /// <summary>Suggested deck archetype derived from final analysis context.</summary>
    public CutLabArchetypeSuggestion? ArchetypeSuggestion { get; init; }

    /// <summary>The current derived working-list round plan.</summary>
    public CutLabRoundPlan? RoundPlan { get; init; }

    internal CutLabSimulationResult? TransientBaseline { get; init; }

    /// <summary>Scryfall cards resolved for the final analysis pass, used by the page adapter for card text.</summary>
    internal IReadOnlyList<ScryfallCardData> ResolvedCards { get; init; } = [];

    /// <summary>Per-card combo membership keyed by normalized card name, used by the page adapter for combo badges.</summary>
    internal IReadOnlyDictionary<string, CutLabCardComboMembership> CardComboMembership { get; init; } =
        new Dictionary<string, CutLabCardComboMembership>(CutLabCardNames.Comparer);
}
