namespace DeckFlow.Core.Manabase;

/// <summary>First-cast estimate by an inclusive turn deadline using the Manabase simulation.</summary>
/// <param name="CommanderName">The commander available from the command zone in this goal.</param>
/// <param name="DeadlineTurn">The last turn on which a cast counts.</param>
/// <param name="Trials">The number of simulated games with the Manabase mulligan policy.</param>
/// <param name="CastTrials">Games where the printed or overridden cost was payable by the deadline.</param>
/// <param name="ManaShortTrials">Failed games with insufficient total spendable mana on the last attempt.</param>
/// <param name="ColorShortTrials">Failed games with sufficient total mana and insufficient pip coverage on the last attempt.</param>
/// <param name="LibraryCards">Number of cards in the simulated library after excluding all commanders.</param>
/// <param name="ModeledLandCards">Library cards represented as lands by the simulator.</param>
/// <param name="ModeledRampCards">Library cards represented as nonland recurring mana sources.</param>
/// <param name="ModeledRitualCards">Library cards represented as one-shot mana sources.</param>
/// <param name="RitualBurstEnabled">Whether the simulation used the ritual burst model.</param>
/// <param name="CompatibleSourceCards">Modeled lands and recurring ramp that can supply at least one required pip, or any recurring source for a generic-only cost.</param>
/// <param name="NaturalCardsSeen">Cards seen with a seven-card opener and one draw each turn, capped at the library size.</param>
/// <param name="NaturalSourceDrawPercent">Chance of seeing at least one compatible recurring source among those cards, regardless of activation or timing.</param>
public sealed record CommanderDeadlineResult(
    string CommanderName,
    int DeadlineTurn,
    int Trials,
    int CastTrials,
    int ManaShortTrials,
    int ColorShortTrials,
    int LibraryCards,
    int ModeledLandCards,
    int ModeledRampCards,
    int ModeledRitualCards,
    bool RitualBurstEnabled,
    int CompatibleSourceCards,
    int NaturalCardsSeen,
    double NaturalSourceDrawPercent)
{
    /// <summary>Optional outcome for keeping a named answer available after the first commander cast.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CommanderAnswerHoldResult? AnswerHold { get; init; }

    /// <summary>Percentage of simulated games where the commander could be cast by the deadline.</summary>
    public double PlayablePercent => 100.0 * CastTrials / Trials;
}
