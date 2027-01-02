using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Tracks temporary protection granted to table permanents.</summary>
internal static class TableProtection
{
    internal static bool ProtectsPermanents(GoldfishCard card) =>
        card.Types.HasFlag(CardType.Instant) && (card.SpellResponse is { Gift: true }
            || card.Rules.Any(rule => rule.When == GoldfishRuleEvent.SpellResolution
                && rule.Actions is [{ Action: GoldfishOperation.ProtectPermanents }]));

    /// <summary>Only permanents present when the spell resolves gain the abilities.</summary>
    internal static void Grant(GoldfishPlayer player, bool indestructible = true)
    {
        foreach (Permanent permanent in player.Board)
        {
            permanent.TemporaryHexproof = true;
            permanent.TemporaryIndestructible |= indestructible;
        }
    }

    /// <summary>Checks whether opponents may target the permanent.</summary>
    internal static bool IsActive(GoldfishPlayer player, Permanent permanent) =>
        permanent.HasProtectiveEquipment || permanent.HasSelfHexproof || player.HasTurnHexproof(permanent)
        || permanent.TemporaryHexproof;

    /// <summary>Checks whether a temporary effect currently makes the permanent indestructible.</summary>
    internal static bool IsIndestructible(GoldfishPlayer player, Permanent permanent) =>
        permanent.TemporaryIndestructible || player.GrantsIndestructible(permanent);
}

internal sealed partial class TableGame
{
    internal bool TryGrantDeathReturn(Seat owner, Permanent target, TableRemoval.Interaction threat)
    {
        var player = owner.Player;
        if (Finished || owner.Loss is not null || !target.Creature || target.Id < player.CommanderCount
            || target.ReturnTappedTurn == Turn || threat.Kind != TableRemoval.Kind.Targeted
            || threat.Exile || threat.Bounces || TableProtection.IsIndestructible(player, target)
            || threat.TargetRule?.Action is GoldfishTargetProfile.Operation.Shuffle or GoldfishTargetProfile.Operation.PhaseOut
            || threat.SpellDamage > 0 && !TableCombat.HasLethalDamage(player, target,
                threat.SpellDamage + (StackPilot?.MarkedDamage(target) ?? target.LegacyDamage)))
        {
            return false;
        }
        foreach (int id in player.Hand)
        {
            var card = player.Card(id);
            if (card.SpellMode is not { Action: GoldfishSpellAction.GrantDeathReturn } mode
                || !player.MayCast(id) || !player.LegalSpellTarget(card, target)
                || !player.Mana.PayForSpell(card, target, player.CostToPay(id, out int tax), tax,
                    unavailable: [id], effectLife: mode.Amount))
            {
                continue;
            }
            return player.Cast(id, modeTarget: target);
        }
        return false;
    }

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
