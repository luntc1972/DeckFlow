using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;
using Seat = DeckFlow.Core.Goldfish.TableGame.Seat;

namespace DeckFlow.Core.Goldfish;

internal static class TableCombat
{
    private readonly record struct Fighter(Permanent Permanent, int Power, int Toughness, bool Infect, int Toxic,
        bool Lifelink, bool Flying, bool Deathtouch, bool Indestructible)
    {
        internal int LifeDamage(int damage) => Infect ? 0 : damage;
        internal int Poison(int damage) => damage == 0 ? 0 : Toxic + (Infect ? damage : 0);
        internal int DamageToBlocker(Fighter blocker)
        {
            if (!Permanent.HasTrample)
            {
                return Power;
            }

            int lethal = Deathtouch ? Math.Min(1, blocker.Toughness) : blocker.Toughness;
            return Math.Min(Power, Math.Max(0, lethal));
        }

        internal bool DealsLethalDamage(Fighter target, int damage) =>
            target.Toughness <= 0 || damage > 0 && (Infect && damage >= target.Toughness
                || !target.Indestructible && (Deathtouch || damage >= target.Toughness));
    }

    internal static void Attack(TableGame game, Seat attacker, Permanent[] ready)
    {
        Fighter[] attackers = Fighters(attacker, ready);
        Seat? defender = null;
        Fighter[] blockers = [];
        bool lethal = false;
        int start = Array.IndexOf(game.Order, attacker.Position);
        Span<int> blocks = attackers.Length <= 128 ? stackalloc int[attackers.Length] : new int[attackers.Length];
        for (int offset = 1; offset < TableSimulator.SeatCount; offset++)
        {
            Seat opponent = game.SeatAtOffset(start, offset);
            if (opponent.Loss is not null || (defender is not null && opponent.Life >= defender.Life))
            {
                continue;
            }

            Fighter[] available = Blockers(opponent);
            AssignBlocks(attacker, opponent, attackers, available, blocks);
            if (Lethal(attacker, opponent, attackers, available, blocks))
            {
                defender = opponent;
                blockers = available;
                lethal = true;
            }
        }

        if (defender is null)
        {
            defender = game.OpponentWithHighestThreat(attacker);
            if (defender is null)
            {
                return;
            }

            blockers = Blockers(defender);
        }

        var declared = new List<Permanent>(attackers.Length);
        foreach (Fighter fighter in attackers)
        {
            if (lethal || !HasSafeBlock(fighter, blockers))
            {
                declared.Add(fighter.Permanent);
                if (!fighter.Permanent.Card.HasVigilance)
                {
                    attacker.Player.Tap(fighter.Permanent);
                }
            }
        }

        int winotaSources = attacker.Player.WinotaSources;
        int winotaLooks = winotaSources == 0 ? 0 : winotaSources * declared.Count(creature => !GoldfishWinota.IsHuman(creature.Card));
        foreach (Permanent creature in declared)
        {
            attacker.Player.FireAttackTriggers(creature);
            if (attacker.Loss is not null || defender.Loss is not null)
            {
                break;
            }
        }

        if (declared.Count == 0 || attacker.Loss is not null)
        {
            return;
        }

        if (defender.Loss is null)
        {
            attacker.Player.Fire(Trigger.TeamAttack);
        }

        var stillAttacking = declared.ToHashSet();
        for (int i = 0; i < winotaLooks && attacker.Loss is null; i++)
        {
            if (attacker.Player.ResolveWinotaLook(defender.Loss is null) is { } entrant)
            {
                stillAttacking.Add(entrant);
            }
        }

        if (attacker.Loss is not null || defender.Loss is not null)
        {
            return;
        }

        attackers = Fighters(attacker, attacker.Player.Board.Where(stillAttacking.Contains));
        blockers = Blockers(defender);
        blocks = attackers.Length <= blocks.Length ? blocks[..attackers.Length] : new int[attackers.Length];
        AssignBlocks(attacker, defender, attackers, blockers, blocks);
        if (Lethal(attacker, defender, attackers, blockers, blocks))
        {
            for (int i = 0; i < attackers.Length; i++)
            {
                if (blocks[i] >= 0 || !TableGame.TryInstantRemoval(defender, attacker, attackers[i].Permanent))
                {
                    continue;
                }

                if (game.Finished || attacker.Loss is not null || defender.Loss is not null)
                {
                    return;
                }

                // Blocks stay assigned while removal and its triggers change the battlefield.
                var attackerStats = new GoldfishEffects.BoardStats(attacker.Player);
                for (int j = 0; j < attackers.Length; j++)
                {
                    attackers[j] = ReadFighter(attacker.Player, attackerStats, attackers[j].Permanent);
                }

                var defenderStats = new GoldfishEffects.BoardStats(defender.Player);
                for (int j = 0; j < blockers.Length; j++)
                {
                    blockers[j] = ReadFighter(defender.Player, defenderStats, blockers[j].Permanent);
                }
                break;
            }
        }

        DealDamage(game, attacker, defender, attackers, blockers, blocks);
    }

    private static Fighter[] Fighters(Seat seat, IEnumerable<Permanent> board)
    {
        var stats = new GoldfishEffects.BoardStats(seat.Player);
        return board.Select(creature => ReadFighter(seat.Player, stats, creature)).OrderByDescending(creature => creature.Power).ToArray();
    }

    private static Fighter[] Blockers(Seat seat)
    {
        var stats = new GoldfishEffects.BoardStats(seat.Player);
        return seat.Player.Board.Where(creature => creature.Creature && !creature.Tapped)
            .Select(creature => ReadFighter(seat.Player, stats, creature)).ToArray();
    }

    private static Fighter ReadFighter(GoldfishPlayer player, GoldfishEffects.BoardStats stats, Permanent creature)
    {
        bool infect = false;
        bool lifelink = false;
        bool deathtouch = false;
        bool indestructible = TableProtection.IsIndestructible(player, creature);
        int toxic = 0;
        foreach (Effect effect in creature.Card.Effects)
        {
            if (creature.IsActive(effect))
            {
                infect |= effect.Kind == EffectKind.Infect;
                lifelink |= effect.Kind == EffectKind.Lifelink;
                deathtouch |= effect.Kind == EffectKind.Deathtouch;
                indestructible |= effect.Kind == EffectKind.CombatIndestructible;
                if (effect.Kind == EffectKind.Toxic)
                {
                    toxic += effect.Amount;
                }
            }
        }

        return new Fighter(creature, Math.Max(0, stats.Power(creature)),
            stats.Toughness(creature), infect, toxic, lifelink, stats.HasFlying(creature), deathtouch, indestructible);
    }

    private static bool HasSafeBlock(Fighter attacker, Fighter[] blockers)
    {
        foreach (Fighter blocker in blockers)
        {
            if (SafeKill(attacker, blocker))
            {
                return true;
            }
        }

        return false;
    }

    private static bool SafeKill(Fighter attacker, Fighter blocker) => CanBlock(attacker, blocker)
        && blocker.Power >= attacker.Toughness && attacker.Power < blocker.Toughness;

    private static bool CanBlock(Fighter attacker, Fighter blocker)
    {
        if (attacker.Permanent.TemporaryUnblockable)
        {
            return false;
        }

        GoldfishCard attacking = attacker.Permanent.Card;
        GoldfishCard defending = blocker.Permanent.Card;
        return attacker.Flying
            ? !attacking.HasOtherEvasion && (blocker.Flying || defending.HasReach)
            : !attacking.IsEvasive || (attacking.TrampleCharge.HasValue && !attacking.HasOtherEvasion);
    }

    private static int PriorDamage(Seat attacker, Seat defender, Fighter fighter) =>
        defender.CommanderDamage?.GetValueOrDefault((attacker.Position, fighter.Permanent.Id)) ?? 0;

    private static bool IsCommander(Seat attacker, Fighter fighter) =>
        attacker.Player.IsCommander(fighter.Permanent.Id);

    private static bool Lethal(Seat attacker, Seat defender, Fighter[] attackers, Fighter[] blockers, ReadOnlySpan<int> blocks)
    {
        int life = 0;
        int lifeGain = 0;
        int poison = defender.Poison;
        for (int i = 0; i < attackers.Length; i++)
        {
            Fighter fighter = attackers[i];
            int playerDamage = fighter.Power;
            if (blocks[i] >= 0)
            {
                Fighter blocker = blockers[blocks[i]];
                playerDamage -= fighter.DamageToBlocker(blocker);
                if (blocker.Lifelink)
                {
                    lifeGain += blocker.Power;
                }
            }

            life += fighter.LifeDamage(playerDamage);
            poison += fighter.Poison(playerDamage);
            if (playerDamage > 0 && IsCommander(attacker, fighter)
                && PriorDamage(attacker, defender, fighter) + playerDamage >= PodRules.CommanderDamage)
            {
                return true;
            }
        }

        return life >= defender.Life + lifeGain || poison >= PodRules.LethalPoison;
    }

    private static void AssignBlocks(Seat attacker, Seat defender, Fighter[] attackers, Fighter[] blockers, Span<int> blocks)
    {
        blocks.Fill(-1);
        int remaining = blockers.Length;
        if (remaining == 0)
        {
            return;
        }

        Span<bool> used = blockers.Length <= 128 ? stackalloc bool[blockers.Length] : new bool[blockers.Length];
        for (int i = 0; i < attackers.Length && remaining > 0; i++)
        {
            for (int j = 0; j < blockers.Length; j++)
            {
                if (!used[j] && SafeKill(attackers[i], blockers[j]))
                {
                    blocks[i] = j;
                    used[j] = true;
                    remaining--;
                    break;
                }
            }
        }

        if (remaining == 0 || !Lethal(attacker, defender, attackers, blockers, blocks))
        {
            return;
        }

        for (int i = 0; i < attackers.Length; i++)
        {
            if (blocks[i] >= 0)
            {
                continue;
            }

            int smallest = -1;
            for (int j = 0; j < blockers.Length; j++)
            {
                if (!used[j] && CanBlock(attackers[i], blockers[j])
                    && (smallest < 0 || blockers[j].Power < blockers[smallest].Power))
                {
                    smallest = j;
                }
            }

            if (smallest < 0)
            {
                continue;
            }

            blocks[i] = smallest;
            used[smallest] = true;
            if (--remaining == 0 || !Lethal(attacker, defender, attackers, blockers, blocks))
            {
                return;
            }
        }
    }

    private static void DealDamage(TableGame game, Seat attacker, Seat defender, Fighter[] attackers, Fighter[] blockers,
        ReadOnlySpan<int> blocks)
    {
        int damage = 0;
        int lifeGain = 0;
        int defenderLifeGain = 0;
        bool commanderLethal = false;
        List<Permanent>? attackingDeaths = null;
        List<Permanent>? defendingDeaths = null;
        for (int i = 0; i < attackers.Length; i++)
        {
            Fighter fighter = attackers[i];
            if (fighter.Permanent.Removed)
            {
                continue;
            }

            int playerDamage = fighter.Power;
            if (blocks[i] >= 0)
            {
                Fighter blocker = blockers[blocks[i]];
                if (!blocker.Permanent.Removed)
                {
                    int assigned = fighter.DamageToBlocker(blocker);
                    playerDamage -= assigned;
                    if (fighter.Lifelink)
                    {
                        lifeGain += assigned;
                    }
                    if (blocker.Lifelink)
                    {
                        defenderLifeGain += blocker.Power;
                    }

                    if (ReceiveDamage(defender.Player, fighter, blocker, assigned))
                    {
                        (defendingDeaths ??= []).Add(blocker.Permanent);
                    }
                    if (ReceiveDamage(attacker.Player, blocker, fighter, blocker.Power))
                    {
                        (attackingDeaths ??= []).Add(fighter.Permanent);
                    }
                }

                if (!fighter.Permanent.HasTrample)
                {
                    playerDamage = 0;
                }
            }

            if (playerDamage <= 0)
            {
                continue;
            }

            if (fighter.Lifelink)
            {
                lifeGain += playerDamage;
            }
            damage += fighter.LifeDamage(playerDamage);
            defender.Poison += fighter.Poison(playerDamage);
            attacker.Player.QueueCombatDamage(fighter.Permanent, playerDamage);
            if (IsCommander(attacker, fighter))
            {
                int total = PriorDamage(attacker, defender, fighter) + playerDamage;
                (defender.CommanderDamage ??= new())[(attacker.Position, fighter.Permanent.Id)] = total;
                commanderLethal |= total >= PodRules.CommanderDamage;
            }
        }

        game.ResolveCombat(attacker, defender, damage, lifeGain, defenderLifeGain, commanderLethal, attackingDeaths, defendingDeaths);
    }

    private static bool ReceiveDamage(GoldfishPlayer targetPlayer, Fighter source, Fighter target, int damage)
    {
        if (source.Infect)
        {
            GoldfishEffects.AddPowerCounters(targetPlayer, target.Permanent, -damage);
        }

        return source.DealsLethalDamage(target, damage);
    }
}
