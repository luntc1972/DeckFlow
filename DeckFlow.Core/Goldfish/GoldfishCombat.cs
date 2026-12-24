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

        int exalted = 0;
        GoldfishRival? soloTarget = null;
        if (player.HasCombatKeywords)
        {
            foreach (var source in player.Board)
            {
                exalted += Keyword(source, EffectKind.Exalted);
            }

            if (exalted > 0 && attackers.Length > 1 && !FullAttackIsLethal(player, attackers, rivals[0]))
            {
                foreach (var attacker in attackers)
                {
                    int power = GoldfishEffects.Power(player, attacker) + exalted;
                    soloTarget = Array.Find(rivals, rival => IsLethal(player, attacker, rival, power));
                    if (soloTarget is not null)
                    {
                        attackers = [attacker];
                        break;
                    }
                }
            }

            if (attackers.Length == 1)
            {
                attackers[0].TemporaryPower += exalted;
            }
        }

        // Lock in targets and finish declaring before any trigger can change power or create tokens.
        var targets = new GoldfishRival[attackers.Length];
        int targetIndex = 0;
        int assignedPower = 0;
        int assignedPoison = 0;
        for (int i = 0; i < attackers.Length; i++)
        {
            var creature = attackers[i];
            creature.Tapped = !creature.Card.HasVigilance;
            var target = soloTarget ?? rivals[targetIndex];
            targets[i] = target;
            int power = Math.Max(0, GoldfishEffects.Power(player, creature));
            if (player.HasCombatKeywords)
            {
                var (life, poison, _) = DamageEstimate(creature, power);
                assignedPower += life;
                assignedPoison += poison;
            }
            else
            {
                assignedPower += power;
            }

            if ((assignedPower >= target.Life || assignedPoison + target.Poison >= GoldfishRival.LethalPoison)
                && targetIndex < rivals.Length - 1)
            {
                targetIndex++;
                assignedPower = 0;
                assignedPoison = 0;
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
            player.CommanderEnteredOrAttacked(creature);
        }

        List<(GoldfishPlayer.Permanent Token, GoldfishRival Target)>? extraAttackers = null;
        if (player.HasCombatKeywords && !player.Game.Finished)
        {
            int battleCry = 0;
            for (int i = 0; i < attackers.Length && !player.Game.Finished; i++)
            {
                var attacker = attackers[i];
                battleCry += Keyword(attacker, EffectKind.BattleCry);
                int count = Keyword(attacker, EffectKind.Mobilize);
                for (int j = 0; j < count && !player.Game.Finished; j++)
                {
                    var token = GoldfishEffects.CreateToken(player, 1, attacking: true);
                    (extraAttackers ??= new()).Add((token, targets[i]));
                }

                int myriad = Keyword(attacker, EffectKind.Myriad);
                for (int j = 0; j < myriad && !player.Game.Finished; j++)
                {
                    foreach (GoldfishRival rival in rivals)
                    {
                        if (rival != targets[i] && rival.Alive && !player.Game.Finished)
                        {
                            var copy = player.CopyAttacking(attacker);
                            (extraAttackers ??= new()).Add((copy, rival));
                        }
                    }
                }
            }

            foreach (var attacker in attackers)
            {
                attacker.TemporaryPower += battleCry - Keyword(attacker, EffectKind.BattleCry);
            }

            if (extraAttackers is not null)
            {
                foreach (var (token, _) in extraAttackers)
                {
                    token.TemporaryPower += battleCry;
                }
            }
        }

        if (!player.Game.Finished)
        {
            player.Fire(Trigger.TeamAttack);
        }

        Outcome method = Outcome.Combat;
        List<GoldfishPlayer.Permanent>? deaths = player.BatchDeaths ? new() : null;
        bool passive = player.Game.Profile is null;
        int countAttacking = attackers.Length + (extraAttackers?.Count ?? 0);
        for (int i = 0; i < countAttacking && !player.Game.Finished; i++)
        {
            var (creature, target) = i < attackers.Length ? (attackers[i], targets[i]) : extraAttackers![i - attackers.Length];
            double fail = creature.Card.IsEvasive ? PodRules.EvasiveAttackFailure : PodRules.GroundAttackFailure;
            if (creature.Removed)
            {
                continue;
            }

            if (target.Alive && (passive || player.CombatRoll() >= fail))
            {
                bool infect = player.HasCombatKeywords && Keyword(creature, EffectKind.Infect) > 0;
                bool lifelink = player.HasCombatKeywords && Keyword(creature, EffectKind.Lifelink) > 0;
                int toxic = player.HasCombatKeywords ? Keyword(creature, EffectKind.Toxic) : 0;
                int strikes = player.HasCombatKeywords && Keyword(creature, EffectKind.DoubleStrike) > 0 ? 2 : 1;
                for (int strike = 0; strike < strikes && target.Alive && !creature.Removed && !player.Game.Finished; strike++)
                {
                    int power = Math.Max(0, GoldfishEffects.Power(player, creature));
                    target.Life -= infect ? 0 : power;
                    if (power > 0)
                    {
                        target.Poison += toxic + (infect ? power : 0);
                        if (target.Poison >= GoldfishRival.LethalPoison)
                        {
                            method = Outcome.Combat;
                        }
                        if (lifelink)
                        {
                            player.GainLife(power);
                        }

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

        if (extraAttackers is not null)
        {
            foreach (var (token, _) in extraAttackers)
            {
                if (token.LeavesAfterCombat && !token.Removed)
                {
                    player.RemoveFromBoard(token);
                }
            }
        }
    }

    private static bool FullAttackIsLethal(GoldfishPlayer player, GoldfishPlayer.Permanent[] attackers, GoldfishRival target)
    {
        int life = 0;
        int poison = target.Poison;
        foreach (var attacker in attackers)
        {
            var (lifeDamage, poisonDamage, damage) = DamageEstimate(attacker, Math.Max(0, GoldfishEffects.Power(player, attacker)));
            life += lifeDamage;
            poison += poisonDamage;
            if (life >= target.Life || poison >= GoldfishRival.LethalPoison
                || (attacker.Id >= 0 && attacker.Id < player.CommanderCount
                    && damage + target.CommanderDamage[attacker.Id] >= PodRules.CommanderDamage))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsLethal(GoldfishPlayer player, GoldfishPlayer.Permanent attacker, GoldfishRival rival, int power)
    {
        var (life, poison, damage) = DamageEstimate(attacker, Math.Max(0, power));
        return life >= rival.Life || poison + rival.Poison >= GoldfishRival.LethalPoison
            || (attacker.Id >= 0 && attacker.Id < player.CommanderCount
                && damage + rival.CommanderDamage[attacker.Id] >= PodRules.CommanderDamage);
    }

    private static (int Life, int Poison, int Damage) DamageEstimate(GoldfishPlayer.Permanent attacker, int power)
    {
        int strikes = Keyword(attacker, EffectKind.DoubleStrike) > 0 ? 2 : 1;
        bool infect = Keyword(attacker, EffectKind.Infect) > 0;
        int damage = power * strikes;
        int poison = power > 0 ? Keyword(attacker, EffectKind.Toxic) * strikes : 0;
        return (infect ? 0 : damage, poison + (infect ? damage : 0), damage);
    }

    private static int Keyword(GoldfishPlayer.Permanent permanent, EffectKind kind)
    {
        if (permanent.Removed || permanent.Land || (!permanent.Creature && kind != EffectKind.Exalted))
        {
            return 0;
        }

        int amount = 0;
        foreach (var effect in permanent.Card.Effects)
        {
            if (effect.Kind == kind && permanent.Charge >= effect.MinimumCharge)
            {
                amount += effect.Amount;
            }
        }

        return amount;
    }
}
