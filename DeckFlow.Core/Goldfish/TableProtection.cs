using System.Runtime.CompilerServices;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Tracks temporary protection granted to table permanents.</summary>
internal static class TableProtection
{
    private const string HeroicOracle = "Permanents you control gain hexproof and indestructible until end of turn.";
    private static readonly ConditionalWeakTable<Permanent, ProtectedTurn> Interventions = new();

    /// <summary>Checks that the card matches the supported Heroic Intervention wording.</summary>
    internal static bool IsExactHeroicIntervention(GoldfishCard card) =>
        card.Name == "Heroic Intervention" && card.Types.HasFlag(CardType.Instant)
        && card.OracleText.Trim() == HeroicOracle;

    /// <summary>Gives the player's current permanents Heroic Intervention protection for this turn.</summary>
    internal static void Grant(GoldfishPlayer player)
    {
        foreach (Permanent permanent in player.Board)
        {
            Interventions.GetValue(permanent, static _ => new ProtectedTurn()).Turn = player.Driver.Turn;
        }
    }

    /// <summary>Checks whether the permanent still has Heroic Intervention protection this turn.</summary>
    internal static bool IsActive(GoldfishPlayer player, Permanent permanent) =>
        player.SpockProtected(permanent) || HasIntervention(player, permanent);

    /// <summary>Only protection that grants indestructible can prevent a sweeper.</summary>
    private static bool HasIntervention(GoldfishPlayer player, Permanent permanent) =>
        Interventions.TryGetValue(permanent, out var granted) && granted.Turn == player.Driver.Turn;

    /// <summary>Checks whether a temporary effect currently makes the permanent indestructible.</summary>
    internal static bool IsIndestructible(GoldfishPlayer player, Permanent permanent) =>
        permanent.TemporaryIndestructible || player.SpockIndestructible(permanent) || HasIntervention(player, permanent);

    /// <summary>Stores the turn during which the granted protection applies to one permanent.</summary>
    private sealed class ProtectedTurn
    {
        internal int Turn { get; set; }
    }
}

/// <summary>Handles legal Heroic Intervention responses to table removal.</summary>
internal sealed partial class TableGame
{
    /// <summary>Checks that the card matches the supported Heroic Intervention wording.</summary>
    private static bool IsExactHeroicIntervention(GoldfishCard card) => TableProtection.IsExactHeroicIntervention(card);

    /// <summary>Attempts to pay for and resolve Heroic Intervention in response to targeted removal.</summary>
    private bool TryHeroicIntervention(Seat owner, Permanent target, TableRemoval.Interaction incoming)
    {
        var player = owner.Player;
        if (Finished || owner.Loss is not null || target.Removed || incoming.Kind != TableRemoval.Kind.Targeted
            || !player.Board.Contains(target) || TableProtection.IsActive(player, target))
        {
            return false;
        }

        foreach (int id in player.Hand)
        {
            if (!IsExactHeroicIntervention(player.Card(id))
                || !player.MayCast(id) || !player.Mana.Pay(player.CostToPay(id, out int tax), tax,
                    effectLife: GoldfishCastForecast.LifeLoss(player, id)))
            {
                continue;
            }

            // Apply protection before the cast scope releases opposing cast triggers.
            using var castScope = player.Driver.DeferCastTriggers();
            if (!player.Cast(id) || Finished || owner.Loss is not null)
            {
                return false;
            }

            TableProtection.Grant(player);
            return TableProtection.IsActive(player, target);
        }

        return false;
    }
}
