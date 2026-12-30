using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using ManaColor = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Models Casal’s transformed face and combat trigger.</summary>
internal static class GoldfishCasal
{
    private const string Front = "Casal, Lurkwood Pathfinder";
    private const string Back = "Casal, Pathbreaker Owlbear";
    private const string Attack = "Whenever Casal attacks, you may pay {1}{G}. If you do, transform her.";
    private const string FrontText = "Vigilance\nWhen Casal enters, search your library for a Forest card, put it onto the battlefield tapped, then shuffle.\n" + Attack;
    private const string Transform = "When this creature transforms into Casal, Pathbreaker Owlbear, other legendary creatures you control get +2/+2 and gain trample until end of turn.";
    private const string Upkeep = "At the beginning of your upkeep, transform Casal.";
    private const string BackKeywords = "Vigilance, trample";
    private const string BackText = BackKeywords + "\n" + Transform + "\n" + Upkeep;

    private static readonly Cost AttackCost = new() { Generic = 1, Symbols = [new Symbol(ManaColor.Green)] };

    /// <summary>Identifies the transformed face used during combat.</summary>
    internal static GoldfishCard? BackFace(ScryfallCardData raw, GoldfishCard card)
    {
        if (raw.CardFaces is not [var front, var back] || front.Name != Front || back.Name != Back
            || front.Power != "3" || front.Toughness != "3" || back.Power != "6" || back.Toughness != "6"
            || front.OracleText?.Trim().ReplaceLineEndings("\n") != FrontText
            || back.OracleText?.Trim().ReplaceLineEndings("\n") != BackText)
        {
            return null;
        }

        return card with
        {
            Power = 6,
            Toughness = 6,
            CreatureSubtypes = ["Bird", "Bear"],
            HasVigilance = true,
            TrampleCharge = 0,
            IsEvasive = true,
            LandsToBattlefield = 0,
            LandsToHand = 0,
            Search = null,
            Effects = [],
            EffectLineIndexes = [],
            OracleText = BackText,
        };
    }

    /// <summary>Recognizes the supported Casal ability in a line of rules text.</summary>
    internal static GoldfishOracleLine ReadLine(GoldfishOracleLine line)
        => line.Text is Attack or BackKeywords or Transform or Upkeep
            ? line with { Status = GoldfishLineStatus.Read } : line;

    /// <summary>Applies Casal’s trigger when the transformed permanent attacks.</summary>
    internal static void AttackWithCasal(GoldfishPlayer player, Permanent creature)
    {
        if (creature.Removed || creature.Card.CasalBackFace is not { } back
            || !player.Mana.Pay(AttackCost, reserve: player.Policy.TableReserve()) || creature.Removed || player.Driver.Finished)
        {
            return;
        }

        creature.SetFace(back);
        foreach (Permanent other in player.Board)
        {
            if (other != creature && other.Creature && other.Card.IsLegendary)
            {
                other.TemporaryPower += 2;
                other.TemporaryToughness += 2;
                other.TemporaryTrample = true;
            }
        }
    }
}
