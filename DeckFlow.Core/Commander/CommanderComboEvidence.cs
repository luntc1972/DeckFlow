namespace DeckFlow.Core.Commander;

/// <summary>The caller's evidence about two-card combos in the deck.</summary>
/// <remarks>
/// Callers must build this evidence from <c>SpellbookTwoCardCombos.Select</c> output.
/// A null or unavailable combo result maps to <see cref="Unavailable"/>, never
/// <see cref="CheckedNone"/>.
/// </remarks>
public sealed class CommanderComboEvidence
{
    private CommanderComboEvidence(
        CommanderComboEvidenceStatus status,
        IReadOnlyList<CommanderTwoCardCombo> pairs)
    {
        Status = status;
        Pairs = pairs;
    }

    /// <summary>Gets the evidence for an unavailable combo check.</summary>
    public static CommanderComboEvidence Unavailable { get; } =
        new(CommanderComboEvidenceStatus.Unavailable, []);

    /// <summary>Gets the evidence for a completed combo check with no two-card combos.</summary>
    public static CommanderComboEvidence CheckedNone { get; } =
        new(CommanderComboEvidenceStatus.CheckedNone, []);

    /// <summary>Gets the result of the combo check.</summary>
    public CommanderComboEvidenceStatus Status { get; }

    /// <summary>Gets the confirmed two-card combos.</summary>
    public IReadOnlyList<CommanderTwoCardCombo> Pairs { get; }

    /// <summary>Builds evidence from the selected pairs returned by the caller's combo check.</summary>
    /// <param name="pairs">Selected pairs, or null if the combo result was unavailable.</param>
    /// <returns>The evidence for the supplied combo result.</returns>
    public static CommanderComboEvidence FromPairs(IReadOnlyList<CommanderTwoCardCombo>? pairs)
    {
        if (pairs is null)
        {
            return Unavailable;
        }

        var snapshot = pairs.ToArray();
        return snapshot.Length == 0
            ? CheckedNone
            : new CommanderComboEvidence(CommanderComboEvidenceStatus.Found, Array.AsReadOnly(snapshot));
    }
}
