using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishStatistics;

namespace DeckFlow.Core.Goldfish;

internal static class GoldfishCombat
{
    internal static void Attack(GoldfishPlayer player)
    {
        player.Fire(Trigger.CombatStart);
        if (player.Game.Finished || Target(player) is not { } target)
        {
            return;
        }

        // Declare attackers together before resolving attack triggers and damage.
        int count = player.Board.Count;
        Span<bool> attacks = count <= 256 ? stackalloc bool[count] : new bool[count];
        bool attacking = false;
        for (int i = 0; i < count; i++)
        {
            var creature = player.Board[i];
            attacks[i] = creature.Creature && !creature.Tapped && player.Ready(creature);
            if (attacks[i])
            {
                creature.Tapped = true;
                attacking = true;
                GoldfishEffects.Apply(player, creature.Card, Trigger.SelfAttack, creature);
            }
        }

        if (!attacking)
        {
            return;
        }

        player.Fire(Trigger.TeamAttack);
        Outcome method = Outcome.Combat;
        bool passive = player.Game.Profile is null;
        for (int i = count - 1; i >= 0 && !player.Game.Finished; i--)
        {
            if (!attacks[i])
            {
                continue;
            }

            var creature = player.Board[i];
            double fail = creature.Card.IsEvasive ? PodRules.EvasiveAttackFailure : PodRules.GroundAttackFailure;
            if (target.Alive && (passive || player.CombatRoll() >= fail))
            {
                int power = Math.Max(0, GoldfishEffects.Power(player, creature));
                target.Life -= power;
                if (creature.Id >= 0 && creature.Id < player.CommanderCount)
                {
                    int damage = target.CommanderDamage[creature.Id] += power;
                    if (damage >= PodRules.CommanderDamage && target.Alive)
                    {
                        target.Life = 0;
                        method = Outcome.CommanderDamage;
                    }
                }
            }

            if (!passive && player.CombatRoll() < PodRules.AttackerDeath)
            {
                player.Remove(creature);
            }
        }

        if (!player.Game.Finished)
        {
            player.Game.CheckOpponents(method);
        }
    }

    private static GoldfishRival? Target(GoldfishPlayer player)
    {
        GoldfishRival? best = null;
        int ties = 0;
        foreach (GoldfishRival rival in player.Game.Rivals)
        {
            if (!rival.Alive)
            {
                continue;
            }

            if (best is null || rival.Life < best.Life)
            {
                best = rival;
                ties = 1;
            }
            else if (rival.Life == best.Life && player.PolicyRandom.Next(++ties) == 0)
            {
                best = rival;
            }
        }

        return best;
    }
}
