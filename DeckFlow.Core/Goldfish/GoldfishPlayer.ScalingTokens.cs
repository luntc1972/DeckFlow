using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Creates artifact creature tokens whose power and toughness follow the current board.</summary>
internal sealed partial class GoldfishPlayer
{
    private static readonly GoldfishCard ConstructToken = ScalingTokenCard(
        GoldfishScalingToken.Construct, ManaColor.None, ["Construct"]);
    private static readonly GoldfishCard GnomeSoldierToken = ScalingTokenCard(
        GoldfishScalingToken.GnomeSoldier, ManaColor.White, ["Gnome", "Soldier"]);

    private static GoldfishCard ScalingTokenCard(GoldfishScalingToken kind, ManaColor colors, IReadOnlyList<string> subtypes) => new()
    {
        Name = string.Join(" ", subtypes),
        IsPermanent = true,
        IsCreature = true,
        Types = CardType.Creature | CardType.Artifact,
        Subtypes = subtypes,
        CreatureSubtypes = subtypes,
        PermanentColors = colors,
        CreatureColors = colors,
        Power = 0,
        Toughness = 0,
        ScalingToken = kind,
    };

    private void MakeScalingToken(GoldfishScalingToken kind)
    {
        GoldfishCard card = kind switch
        {
            GoldfishScalingToken.Construct => ConstructToken,
            GoldfishScalingToken.GnomeSoldier => GnomeSoldierToken,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        int extraFood = TookFoodReplacementCount;
        var creature = new Permanent(card, -1, Driver.Turn, false, false, card.Power, Driver.OwnTurns)
        {
            ScalingController = this,
        };
        Board.Add(creature);
        CreatureTokenEntered(creature, extraFood);
    }

    // ArtifactCount includes pooled tokens and all active artifact creatures.
    private int ScalingTokenBonus(GoldfishScalingToken kind) => ArtifactCount
        + (kind == GoldfishScalingToken.GnomeSoldier ? Board.Count(p => !p.Removed && p.Creature && !p.Artifact) : 0);
}
