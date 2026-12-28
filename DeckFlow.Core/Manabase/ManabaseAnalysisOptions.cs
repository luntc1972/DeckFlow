namespace DeckFlow.Core.Manabase;

/// <summary>
/// The user-selected analysis knobs threaded from the form into the Core analyzer. Bundled into
/// one object so the parameter list does not telescope as more modes are added. Defaults keep the
/// historic Casual / Standard behavior for any caller that omits them.
/// </summary>
public sealed record ManabaseAnalysisOptions
{
    /// <summary>The analysis profile (Casual default, cEDH lowers the land target).</summary>
    public ManabaseMode Mode { get; init; } = ManabaseMode.Casual;

    /// <summary>Explicit cEDH intent. The cEDH analysis profile also supplies this intent.</summary>
    public bool CedhIntent { get; init; }

    /// <summary>How heavily to weight the commander's colors (Standard default).</summary>
    public CommanderImportance CommanderImportance { get; init; } = CommanderImportance.Standard;

    /// <summary>
    /// Optional per-card effective-cost overrides (card name → canonical braced cost). Replaces the
    /// printed cost in the castability math for alt/reduced-cost cards. Empty/null = no overrides.
    /// </summary>
    public IReadOnlyDictionary<string, string>? CostOverrides { get; init; }

    /// <summary>Optional user-supplied companion designator; blank/null means "no manual override".</summary>
    public string? CompanionDesignator { get; init; }

    /// <summary>
    /// Optional explicit commander choice from the UI. When supplied it overrides inferred/imported
    /// commander flags, but the selected card must still pass commander eligibility validation.
    /// </summary>
    public string? SelectedCommander { get; init; }

    /// <summary>Inclusive turn deadline for a first commander cast.</summary>
    public int? CommanderByTurn { get; init; }

    /// <summary>Optional answer to keep available after the first commander cast.</summary>
    public string? HoldAnswerName { get; init; }

    /// <summary>
    /// Optional explicit bracket (2-5) for the community baseline. Null in Increment 1a (the mode
    /// picks the bracket); the controller sets it from deck classification / the selector in 1b.
    /// </summary>
    public int? Bracket { get; init; }

    /// <summary>
    /// How <see cref="Bracket"/> was chosen (Auto = deck-classified, Override = user selector).
    /// Null lets the service label it (Override for an explicit bracket, Fallback for the mode default).
    /// </summary>
    public ManabaseBracketSource? BracketSource { get; init; }

    /// <summary>
    /// Whether to classify spells into plan roles. This costs crowd-category and Commander Spellbook
    /// lookups, so it defaults to <see langword="false"/> to keep mana-base page behavior
    /// byte-identical for existing callers.
    /// </summary>
    public bool ClassifyPlanRoles { get; init; }
}
