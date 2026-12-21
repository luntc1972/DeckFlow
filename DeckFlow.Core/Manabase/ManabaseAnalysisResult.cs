namespace DeckFlow.Core.Manabase;

/// <summary>The outcome of a mana-base analysis: the report plus presentation context.</summary>
/// <param name="Report">
/// The computed Karsten §6 report, or <see langword="null"/> when commander selection is required
/// before analysis can continue.
/// </param>
/// <param name="InputSummary">Short human summary of what was analyzed.</param>
/// <param name="Unresolved">Card names Scryfall could not resolve (excluded from the math).</param>
/// <param name="ImportWarning">Optional notice from the deck importer (e.g. a fallback path).</param>
/// <param name="PromptSwapPrompt">Paste-ready prompt asking an LLM for specific land swaps.</param>
/// <param name="Suggestions">Auto-detected alt/reduced-cost suggestions to pre-populate the override box.</param>
/// <param name="Verdict">Optional synthesized plain-language verdict (Casual only when the flag is on).</param>
/// <param name="Budget">Optional ramp/draw slot-budget advisory (Casual only when the flag is on).</param>
/// <param name="ShowPlainLanguage">Whether the UI should surface the plain-language glosses/verdict gate.</param>
public sealed record ManabaseAnalysisResult(
    ManabaseReport? Report,
    string InputSummary,
    IReadOnlyList<string> Unresolved,
    string? ImportWarning,
    string PromptSwapPrompt,
    IReadOnlyList<CostSuggestion> Suggestions,
    ManabaseVerdict? Verdict,
    ManabaseRampDrawBudget? Budget,
    bool ShowPlainLanguage)
{
    /// <summary>Whether the UI should surface the Focused deck-type pill.</summary>
    public bool ShowFocusedTier { get; init; }

    /// <summary>
    /// Whether the deck resolved but no valid commander remained after eligibility validation, so a
    /// user selection is required before a report can be produced.
    /// </summary>
    public bool CommanderSelectionRequired { get; init; }

    /// <summary>
    /// Commander-eligible resolved card names surfaced to the caller when manual commander selection
    /// is required.
    /// </summary>
    public IReadOnlyList<string> CommanderChoices { get; init; } = Array.Empty<string>();

    /// <summary>Whether the command-zone castability affordances were enabled for this result.</summary>
    public bool CommanderCastabilityEnabled { get; init; }

    /// <summary>Whether the tap-analyzer card and paste-artifact section were enabled for this result.</summary>
    public bool ShowTapAnalyzer { get; init; }

    /// <summary>Whether the opening-hand / mulligan-evaluator block was enabled for this result.</summary>
    public bool ShowMulliganEval { get; init; }

    /// <summary>Whether the plan-presence opener stat was enabled (flag on) for this result.</summary>
    public bool ShowPlanPresence { get; init; }

    /// <summary>Whether the cEDH keep-shapes / casual curve-coverage read was enabled for this result.</summary>
    public bool ShowKeepShapes { get; init; }

    /// <summary>Whether the display-only mana-source disclosure sections were enabled for this result.</summary>
    public bool ShowSourceList { get; init; }

    /// <summary>Whether the cEDH-only early-interaction lens was enabled for this result.</summary>
    public bool ShowCedhInteractionLens { get; init; }

    /// <summary>Optional companion castability row modeled outside the analyzed 99.</summary>
    public CardCastability? CompanionRow { get; init; }

    /// <summary>Optional empirical per-bracket community land baseline (present only when the flag is on).</summary>
    public ManabaseCommunityBaseline? CommunityBaseline { get; init; }

    /// <summary>
    /// Override card names that matched no card in the analyzed deck (typo or not-in-deck), so their
    /// line was silently dropped. Surfaced to the user as "not applied" feedback. Empty when every
    /// override bound to a spell.
    /// </summary>
    public IReadOnlyList<string> UnmatchedOverrideNames { get; init; } = Array.Empty<string>();

    /// <summary>Spells resolved for this completed analysis, including their optional plan roles.</summary>
    public IReadOnlyList<SpellRequirement> AnalyzedSpells { get; init; } = Array.Empty<SpellRequirement>();
}
