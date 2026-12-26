namespace DeckFlow.Core.Goldfish;

internal sealed class GoldfishLearnFeatures
{
    internal const int ThreatKinds = 5;
    private const int CastBands = 4;
    private const int HoldOffset = 1;
    private const int ManaOffset = HoldOffset + CastBands * ThreatKinds;
    private const int KeepOffset = ManaOffset + CastBands * 4;
    private const int CardOffset = KeepOffset + 6 * 3 * 2;
    private const int CardStride = CastBands + ThreatKinds + 2;

    private readonly Dictionary<string, int> _cards;

    internal GoldfishLearnFeatures(IEnumerable<string> names)
    {
        _cards = names.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select((name, index) => (name, index))
            .ToDictionary(entry => entry.name, entry => entry.index, StringComparer.Ordinal);
    }

    internal int Size => CardOffset + _cards.Count * CardStride;

    internal static int Band(int turn) => turn switch { <= 3 => 0, <= 6 => 1, <= 9 => 2, _ => 3 };

    private static int TutorBand(int turn) => turn <= 5 ? 0 : 1;

    internal static string BandName(GoldfishDecision decision) => decision.Kind switch
    {
        GoldfishDecisionKind.OpeningHand => "before turn 1",
        GoldfishDecisionKind.Tutor => TutorBand(decision.Turn) == 0 ? "1-5" : "6+",
        _ => Band(decision.Turn) switch { 0 => "1-3", 1 => "4-6", 2 => "7-9", _ => "10+" },
    };

    internal (int Id, GoldfishLearnTerms Terms)[] OptionTerms(GoldfishDecision decision) =>
        decision.Options.Select(option => (option.Id, Terms(decision, option))).ToArray();

    internal GoldfishLearnTerms Terms(GoldfishDecision decision, GoldfishOption option)
    {
        if (decision.Kind == GoldfishDecisionKind.OpeningHand)
        {
            var hand = decision.OpeningHand;
            int lands = Math.Clamp(hand.Lands - 1, 0, 5);
            int cheapMana = Math.Min(hand.CheapMana, 2);
            int kept = hand.CardsKept == PodRules.HandSize ? 0 : 1;
            return option.Id == GoldfishOption.KeepId ? new(KeepOffset + (lands * 3 + cheapMana) * 2 + kept) : default;
        }

        if (decision.Kind == GoldfishDecisionKind.Tutor)
        {
            return new(CardOffset + _cards[option.Name] * CardStride + CastBands + ThreatKinds + TutorBand(decision.Turn));
        }

        int band = Band(decision.Turn);
        int threat = (int)decision.Threat;
        int mana = ManaOffset + band * 4 + Math.Clamp(option.ManaLeft!.Value, 0, 3);
        if (option.Id == GoldfishOption.HoldId)
        {
            return new(HoldOffset + band * ThreatKinds + threat, mana);
        }

        int card = CardOffset + _cards[option.Name] * CardStride;
        return new(card + band, card + CastBands + threat, mana);
    }

    internal static int SupportIndex(GoldfishLearnTerms terms)
    {
        int feature = terms.First;
        if (feature == 0)
        {
            return 0;
        }

        if (feature < ManaOffset)
        {
            return HoldOffset;
        }

        if (feature < CardOffset)
        {
            return KeepOffset;
        }

        int offset = (feature - CardOffset) % CardStride;
        return feature - offset + (offset >= CastBands + ThreatKinds ? CastBands + ThreatKinds : 0);
    }
}

internal readonly record struct GoldfishLearnTerms(int First, int Second = 0, int Third = 0)
{
    internal int this[int index] => index switch { 0 => First, 1 => Second, _ => Third };

    internal double Value(double[] values) => values[First] + values[Second] + values[Third];
}

internal readonly record struct GoldfishLearnSample(
    GoldfishLearnTerms Current, GoldfishLearnTerms Alternative, int Weight, int ScoreDifference)
{
    internal void Contrast(Span<int> terms)
    {
        terms[0] = Alternative.First;
        terms[1] = Alternative.Second;
        terms[2] = Alternative.Third;
        terms[3] = -Current.First;
        terms[4] = -Current.Second;
        terms[5] = -Current.Third;
    }
}
