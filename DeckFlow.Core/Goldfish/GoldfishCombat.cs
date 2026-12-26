using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal static class GoldfishCombat
{
    internal static void Attack(GoldfishPlayer player)
    {
        player.Fire(Trigger.CombatStart);
        if (player.Driver.Finished)
        {
            return;
        }

        var attackers = player.Board.Where(creature => creature.Creature && !creature.Tapped && player.Ready(creature))
            .OrderByDescending(creature => GoldfishEffects.Power(player, creature)).ToArray();
        if (attackers.Length == 0)
        {
            return;
        }

        player.Driver.Attack(attackers);
    }
}
