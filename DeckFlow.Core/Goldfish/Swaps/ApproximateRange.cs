namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Builds sensitivity scenarios for cards with uncertain effect quantities.</summary>
internal static class ApproximateRange
{
    /// <summary>Shifts supported estimates in a deck to the requested end of their range.</summary>
    internal static GoldfishDeck Shift(GoldfishDeck deck, IReadOnlySet<string> cardNames, bool high)
    {
        var names = cardNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Checks whether an estimate is eligible for this sensitivity run.
        bool ShouldShift(GoldfishCard card) => card.HasApproximateReading && names.Contains(card.Name);

        if (!deck.Commanders.Concat(deck.Library).Any(ShouldShift))
            return deck;

        // Rebuilds an affected card with adjusted effect quantities.
        GoldfishCard ShiftCard(GoldfishCard card) => ShouldShift(card)
            ? card with { Effects = Array.AsReadOnly(card.Effects.Select(ShiftEffect).ToArray()) }
            : card;

        // Adjusts one estimate and preserves the remaining effect rules.
        GoldfishCard.Effect ShiftEffect(GoldfishCard.Effect effect)
        {
            if (effect.Approximation is not { } approximation)
                return effect;

            bool useHigh = effect.Kind == GoldfishCard.EffectKind.LifeLoss ? !high : high;
            if ((useHigh ? approximation.High : approximation.Low) is { } amount)
                return GoldfishScenarios.ReplaceAmount(effect, approximation, amount);

            decimal factor = useHigh ? 1.5m : 0.5m;
            if (approximation.Chance < 1)
                return effect with { Approximation = approximation with { Chance = Math.Min(1, approximation.Chance * factor) } };

            return GoldfishScenarios.ReplaceAmount(effect,
                approximation with { PerInput = approximation.PerInput * factor }, approximation.Base * factor);
        }

        return new GoldfishDeck(deck.Commanders.Select(ShiftCard).ToArray(), deck.Library.Select(ShiftCard).ToArray(), deck.Combos, deck.CardRules);
    }
}
