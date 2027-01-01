using System.Runtime.CompilerServices;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Tracks temporary protection granted to table permanents.</summary>
internal static class TableProtection
{
    private static readonly ConditionalWeakTable<Permanent, ProtectedTurn> Grants = new();

    internal static bool ProtectsPermanents(GoldfishCard card) =>
        card.Types.HasFlag(CardType.Instant) && card.Rules.Any(rule => rule.When == GoldfishRuleEvent.SpellResolution
            && rule.Actions is [{ Action: GoldfishOperation.ProtectPermanents }]);

    /// <summary>Only permanents present when the spell resolves gain both abilities.</summary>
    internal static void Grant(GoldfishPlayer player)
    {
        foreach (Permanent permanent in player.Board)
        {
            Grants.GetValue(permanent, static _ => new ProtectedTurn()).Turn = player.Driver.Turn;
        }
    }

    /// <summary>Checks whether the permanent still has temporary protection this turn.</summary>
    internal static bool IsActive(GoldfishPlayer player, Permanent permanent) =>
        permanent.HasProtectiveEquipment || player.SpockProtected(permanent) || player.HasTurnHexproof(permanent) || HasGrant(player, permanent);

    /// <summary>Only protection that grants indestructible can prevent a sweeper.</summary>
    private static bool HasGrant(GoldfishPlayer player, Permanent permanent) =>
        Grants.TryGetValue(permanent, out var granted) && granted.Turn == player.Driver.Turn;

    /// <summary>Checks whether a temporary effect currently makes the permanent indestructible.</summary>
    internal static bool IsIndestructible(GoldfishPlayer player, Permanent permanent) =>
        permanent.TemporaryIndestructible || player.GrantsIndestructible(permanent) || HasGrant(player, permanent);

    /// <summary>Stores the turn during which the granted protection applies to one permanent.</summary>
    private sealed class ProtectedTurn
    {
        internal int Turn { get; set; }
    }
}

internal sealed partial class TableGame
{
    // Cast through the usual path. The pilot puts a spell on the stack and legacy resolves it inline.
    internal bool TryProtectPermanent(Seat owner, Permanent target)
    {
        var player = owner.Player;
        if (Finished || owner.Loss is not null || target.Removed
            || !player.Board.Contains(target) || TableProtection.IsActive(player, target))
        {
            return false;
        }

        foreach (int id in player.Hand)
        {
            if (!TableProtection.ProtectsPermanents(player.Card(id)) || !player.MayCast(id)
                || !player.Mana.Pay(player.CostToPay(id, out int tax), tax, unavailable: [id],
                    effectLife: GoldfishPolicy.LifeLoss(player, id)))
            {
                continue;
            }

            if (!player.Cast(id))
            {
                return false;
            }
            owner.CoreRemovalHeroicInterventionsUsed++;
            return StackPilot is not null || TableProtection.IsActive(player, target);
        }
        return false;
    }
}
