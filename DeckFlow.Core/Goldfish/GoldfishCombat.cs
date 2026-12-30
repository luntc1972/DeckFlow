using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Resolves attacking creatures in a solo simulation.</summary>
internal static class GoldfishCombat
{
    /// <summary>Applies attack triggers and damage for the current combat.</summary>
    internal static void Attack(GoldfishPlayer player)
    {
        player.StartModelCombat();
        player.Fire(Trigger.CombatStart);
        if (player.Driver.Finished)
        {
            return;
        }

        var ready = player.Board.Where(creature => creature.Creature && !creature.Tapped && player.Ready(creature));
        if (!ready.Any())
        {
            return;
        }

        var stats = new GoldfishEffects.BoardStats(player);
        player.Driver.Attack(ready.OrderByDescending(stats.Power).ToArray());
    }
}
