namespace DeckFlow.Core.Manabase;

/// <summary>A first commander cast followed by reserving a named answer's mana across phases.</summary>
/// <param name="AnswerName">The resolved answer name, or the requested name if resolution failed.</param>
/// <param name="Trials">All simulated games, including unscored games.</param>
/// <param name="CommanderNotCastTrials">Games without a modeled commander payment by the deadline.</param>
/// <param name="HeldTrials">Games with the answer in hand and a verified whole-source payment partition.</param>
/// <param name="AnswerMissingTrials">Games where the commander was castable and the answer was unavailable in hand.</param>
/// <param name="InsufficientUntappedManaTrials">Games where the answer was in hand and no legal modeled partition existed.</param>
/// <param name="UnsupportedPaymentTrials">Games where answer identity or mana activation could not be scored.</param>
/// <param name="SearchBudgetTrials">Games where the bounded solver could not complete its search.</param>
/// <param name="UnsupportedReason">Explanation when answer data or known source restrictions prevent scoring.</param>
public sealed record CommanderAnswerHoldResult(
    string AnswerName,
    int Trials,
    int CommanderNotCastTrials,
    int HeldTrials,
    int AnswerMissingTrials,
    int InsufficientUntappedManaTrials,
    int UnsupportedPaymentTrials,
    int SearchBudgetTrials,
    string? UnsupportedReason)
{
    /// <summary>Games whose answer hold could neither be verified nor ruled out.</summary>
    public int UnscoredTrials => UnsupportedPaymentTrials + SearchBudgetTrials;

    /// <summary>Percentage of all games with a verified hold.</summary>
    public double PlayableLowerBoundPercent => 100.0 * HeldTrials / Trials;

    /// <summary>Percentage that would hold if every unscored game were successful.</summary>
    public double PlayableUpperBoundPercent => 100.0 * (HeldTrials + UnscoredTrials) / Trials;
}
