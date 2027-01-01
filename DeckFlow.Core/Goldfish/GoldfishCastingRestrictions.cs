using CardType = DeckFlow.Core.Goldfish.GoldfishCard.CardType;

namespace DeckFlow.Core.Goldfish;

/// <summary>Exact static restrictions from the front faces of battlefield permanents.</summary>
internal static class GoldfishCastingRestrictions
{
    internal enum Kind
    {
        LimitPerTurn,
        OpponentsFromHand,
        OpponentsDuringYourTurn,
    }

    internal enum Spell
    {
        Any,
        Noncreature,
        Nonartifact,
    }

    // Activation types describe the unimplemented rider so its coverage remains partial.
    internal sealed record Rule(string Line, Kind When, Spell Filter = Spell.Any, int Limit = 0,
        CardType ActivationTypes = CardType.None);

    internal static string Normalize(string line) => GoldfishReadingReader.NormalizeLine(line).Replace('’', '\'');
}
