using DeckFlow.Core.Manabase;

namespace DeckFlow.Web.Services.Manabase;

/// <summary>Analysis, override diagnostics, resolved bracket, and feature availability for a run.</summary>
public sealed record ManabaseRunResult(
    ManabaseAnalysisResult Analysis,
    IReadOnlyList<string> NotAppliedOverrides,
    int? RequestedBracket,
    ManabaseBracketSource? RequestedBracketSource,
    bool FocusedTierEnabled,
    bool BaselineEnabled,
    ManabaseMode EffectiveMode);
