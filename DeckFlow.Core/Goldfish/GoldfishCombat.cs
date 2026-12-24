using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishStatistics;

namespace DeckFlow.Core.Goldfish;

internal static class GoldfishCombat
{
    internal static void Attack(GoldfishPlayer player)
    {
        player.Fire(Trigger.CombatStart);
        if (player.Game.Finished)
        {
            return;
        }

        var attackers = player.Board.Where(creature => creature.Creature && !creature.Tapped && player.Ready(creature))
            .OrderByDescending(creature => GoldfishEffects.Power(player, creature)).ToArray();
        if (attackers.Length == 0)
        {
            return;
        }

        var rivals = player.Game.Rivals.Where(rival => rival.Alive).OrderBy(rival => rival.Life)
            .ThenBy(_ => player.PolicyRandom.Next()).ToArray();
        if (rivals.Length == 0)
        {
            return;
        }

        // Lock in targets and finish declaring before any trigger can change power or create tokens.
        var targets = new GoldfishRival[attackers.Length];
        int targetIndex = 0;
        int assignedPower = 0;
        for (int i = 0; i < attackers.Length; i++)
        {
            var creature = attackers[i];
            creature.Tapped = !creature.Card.HasVigilance;
            var target = rivals[targetIndex];
            targets[i] = target;
            assignedPower += Math.Max(0, GoldfishEffects.Power(player, creature));
            if (assignedPower >= target.Life && targetIndex < rivals.Length - 1)
            {
                targetIndex++;
                assignedPower = 0;
            }
        }

        foreach (var creature in attackers)
        {
            if (player.Game.Finished)
            {
                return;
            }

            GoldfishEffects.Apply(player, creature.Card, Trigger.SelfAttack, creature);
            player.Policy.Search.Resolve(creature.Card, Trigger.SelfAttack, creature.Charge);
        }

        if (!player.Game.Finished)
        {
            player.Fire(Trigger.TeamAttack);
        }

        Outcome method = Outcome.Combat;
        List<GoldfishPlayer.Permanent>? deaths = player.BatchDeaths ? new() : null;
        bool passive = player.Game.Profile is null;
        for (int i = 0; i < attackers.Length && !player.Game.Finished; i++)
        {
            var creature = attackers[i];
            var target = targets[i];
            double fail = creature.Card.IsEvasive ? PodRules.EvasiveAttackFailure : PodRules.GroundAttackFailure;
            if (creature.Removed)
            {
                continue;
            }

            if (target.Alive && (passive || player.CombatRoll() >= fail))
            {
                int power = Math.Max(0, GoldfishEffects.Power(player, creature));
                target.Life -= power;
                if (power > 0)
                {
                    GoldfishEffects.Apply(player, creature.Card, Trigger.CombatDamage, creature, power);
                }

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
                if (deaths is not null)
                {
                    deaths.Add(creature);
                }
                else
                {
                    player.Remove(creature);
                }
            }
        }

        if (!player.Game.Finished)
        {
            player.Game.CheckOpponents(method);
        }

        if (deaths is { Count: > 0 })
        {
            player.RemoveCreatures(deaths);
        }
    }

}
