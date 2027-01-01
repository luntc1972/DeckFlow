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

    /// <summary>Additional casts and departed permanents in a speculative payment line.</summary>
    internal readonly record struct Projection(int Total, int Noncreature, int Nonartifact,
        HashSet<GoldfishPlayer.Permanent>? Sacrificed)
    {
        internal Projection After(GoldfishCard spell) => new(Total + 1, Noncreature + (spell.IsCreature ? 0 : 1),
            Nonartifact + ((spell.Types & CardType.Artifact) == 0 ? 1 : 0), Sacrificed);
    }

    internal static string Normalize(string line) => GoldfishReadingReader.NormalizeLine(line).Replace('’', '\'');
}
