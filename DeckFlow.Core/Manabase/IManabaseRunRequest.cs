namespace DeckFlow.Core.Manabase;

/// <summary>
/// The portable request a mana-base run consumes. Web's bindable form and typed callers both implement it,
/// so knob normalization updates the caller's own object before any asynchronous work starts.
/// </summary>
public interface IManabaseRunRequest
{
    /// <summary>The raw deck input: a public URL, pasted export text or a deck revision identifier.</summary>
    string DeckSource { get; }

    /// <summary>Optional deck name; blank is fine.</summary>
    string DeckName { get; }

    /// <summary>Optional manual companion designator; blank is fine.</summary>
    string CompanionName { get; }

    /// <summary>Optional explicit commander choice when the importer needs user help.</summary>
    string SelectedCommander { get; }

    /// <summary>Inclusive turn deadline for a first commander cast.</summary>
    int? CommanderByTurn => null;

    /// <summary>Optional answer to keep available after the first commander cast.</summary>
    string? HoldAnswerName => null;

    /// <summary>Optional reduced or alternative cost overrides, one per line as <c>Card Name: cost</c>.</summary>
    string CostOverridesText { get; }

    /// <summary>The analysis profile. Normalized in place to a defined, available mode.</summary>
    ManabaseMode Mode { get; set; }

    /// <summary>How heavily to weight the commander's colors. Normalized in place to a defined value.</summary>
    CommanderImportance CommanderImportance { get; set; }

    /// <summary>Optional community-baseline bracket (2-5). Null means auto-classify. Normalized in place.</summary>
    int? Bracket { get; set; }
}
