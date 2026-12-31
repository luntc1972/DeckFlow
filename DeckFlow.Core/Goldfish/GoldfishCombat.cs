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
        var stack = (player.Driver as TableGame.Seat)?.Game.StackPilot;
        if (player.Driver.Finished || stack?.PassPriority(GoldfishStackPilot.TurnStep.BeginningOfCombat) == false)
        {
            return;
        }

        var ready = player.Board.Where(creature => creature.Creature && !creature.Tapped && player.Ready(creature));
        if (player.Driver.Finished || !ready.Any())
        {
            stack?.PassPriority(GoldfishStackPilot.TurnStep.DeclareAttackers);
            return;
        }

        var stats = new GoldfishEffects.BoardStats(player);
        player.Driver.Attack(ready.OrderByDescending(stats.Power).ToArray());
    }
}
