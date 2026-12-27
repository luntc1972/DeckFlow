namespace DeckFlow.Core.Goldfish;

/// <summary>Matched win rates using the low and high amounts for approximate effects.</summary>
/// <param name="LowWinRate">Win rate using the low amounts.</param>
/// <param name="HighWinRate">Win rate using the high amounts.</param>
public sealed record GoldfishScenarios(double LowWinRate, double HighWinRate)
{
    internal const string Caveat = "The truth can lie outside these scenarios because more of something can be worse.";

    /// <summary>Why the two scenario win rates are not bounds on the true win rate.</summary>
    public string Note => Caveat;

    internal string Summary => FormattableString.Invariant($"Scenarios — low win rate {LowWinRate:0.0%}, high win rate {HighWinRate:0.0%}.");

    internal static GoldfishDeck WithAmounts(GoldfishDeck deck, bool low)
    {
        if (!deck.Coverage.HasApproximateCards)
        {
            return deck;
        }

        GoldfishCard AdjustCard(GoldfishCard card) => card.HasApproximateReading
            ? card with { Effects = Array.AsReadOnly(card.Effects.Select(WithAmount).ToArray()) }
            : card;

        GoldfishCard.Effect WithAmount(GoldfishCard.Effect effect)
        {
            if (effect.Approximation is not { } approximation || (low ? approximation.Low : approximation.High) is not { } amount)
            {
                return effect;
            }

            return ReplaceAmount(effect, approximation, amount);
        }

        return new GoldfishDeck(deck.Commanders.Select(AdjustCard).ToArray(), deck.Library.Select(AdjustCard).ToArray(), deck.Combos);
    }

    internal static GoldfishCard.Effect ReplaceAmount(GoldfishCard.Effect effect, GoldfishApproximation approximation,
        decimal amount) => effect with
        {
            Amount = GoldfishApproximation.WholeAmount(amount),
            Approximation = approximation with { Base = amount },
        };
}
