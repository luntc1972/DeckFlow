using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;
using Seat = DeckFlow.Core.Goldfish.TableGame.Seat;

namespace DeckFlow.Core.Goldfish;

/// <summary>Declares table attackers, assigns opposing blockers, and resolves combat damage.</summary>
internal static class TableCombat
{
    /// <summary>Captures one combatant and its current characteristics for the combat calculation.</summary>
    private readonly record struct Fighter(Permanent Permanent, int Power, int Toughness, bool Infect, int Toxic,
        bool Lifelink, bool Flying, bool Deathtouch, bool Indestructible, bool FirstStrike, bool DoubleStrike)
    {
        internal int CombatPower => DoubleStrike ? 2 * Power : Power;
        internal bool StrikesEarly => FirstStrike || DoubleStrike;

        /// <summary>Calculates player life damage after accounting for infect and the supplied combat damage.</summary>
        internal int LifeDamage(int damage) => Infect ? 0 : damage;
        /// <summary>Calculates poison counters from combat damage and the fighter's poison abilities.</summary>
        internal int Poison(int damage) => damage == 0 ? 0 : Toxic + (Infect ? damage : 0);
        /// <summary>Calculates the combat damage that must be assigned to the blocker.</summary>
        internal int DamageToBlocker(Fighter blocker)
        {
            if (!Permanent.HasTrample)
            {
                return Power;
            }

            int lethal = Deathtouch ? Math.Min(1, blocker.Toughness) : blocker.Toughness;
            return Math.Min(Power, Math.Max(0, lethal));
        }

        /// <summary>Checks whether the assigned damage kills the defender under the infect, deathtouch, and indestructible rules.</summary>
        internal bool DealsLethalDamage(Fighter target, int damage) =>
            target.Toughness <= 0 || damage > 0 && (Infect && damage >= target.Toughness
                || !target.Indestructible && (Deathtouch || damage >= target.Toughness));
    }

    /// <summary>Chooses a defender and resolves combat from declaration through damage.</summary>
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

        var stack = game.StackPilot;
        if (declared.Count == 0 || attacker.Loss is not null)
        {
            stack?.PassPriority(GoldfishStackPilot.TurnStep.DeclareAttackers);
            return;
        }

        if (defender.Loss is null)
        {
            attacker.Player.Fire(Trigger.TeamAttack);
        }

        if (stack is null)
        {
            TableGame.AnswerAttackingCreatures(defender, attacker, declared);
        }
        else if (!stack.PassPriority(GoldfishStackPilot.TurnStep.DeclareAttackers))
        {
            return;
        }
        var stillAttacking = declared.ToHashSet();
        attacker.Player.AddStargazerAttackers(stillAttacking);
        for (int i = 0; i < winotaLooks && attacker.Loss is null; i++)
        {
            if (attacker.Player.ResolveWinotaLook(defender.Loss is null) is { } entrant)
            {
                stillAttacking.Add(entrant);
            }
        }

        if (attacker.Loss is not null || (defender.Loss is not null && stack is null))
        {
            return;
        }

        attackers = Fighters(attacker, attacker.Player.Board.Where(stillAttacking.Contains));
        if (stack is not null && defender.Loss is not null)
        {
            if (stack.PassPriority(GoldfishStackPilot.TurnStep.DeclareBlockers))
            {
                PassDamageWithoutDefender(stack, attackers);
            }
            return;
        }
        blockers = Blockers(defender);
        blocks = attackers.Length <= blocks.Length ? blocks[..attackers.Length] : new int[attackers.Length];
        AssignBlocks(attacker, defender, attackers, blockers, blocks);
        bool threatensLethal = Lethal(attacker, defender, attackers, blockers, blocks);
        if (stack is not null)
        {
            int unblocked = blocks.IndexOf(-1);
            GoldfishStackPilot.Aim? target = threatensLethal && unblocked >= 0
                ? new(attacker, attackers[unblocked].Permanent) : null;
            if (!stack.PassBlockers(defender, target))
            {
                return;
            }
            if (defender.Loss is not null)
            {
                PassDamageWithoutDefender(stack, attackers);
                return;
            }
            Refresh(attacker, attackers);
            Refresh(defender, blockers);
        }
        else if (threatensLethal)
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
                Refresh(attacker, attackers);
                Refresh(defender, blockers);
                break;
            }
        }

        Dictionary<Permanent, int>? marked = null;
        if (stack is not null && HasStrikeCombat(attackers, blockers, blocks))
        {
            // Strike abilities are static in the supported profiles. Keep the same combatants across steps.
            marked = [];
            SelectDamageStep(attackers, first: true);
            SelectDamageStep(blockers, first: true);
            DealDamage(game, attacker, defender, attackers, blockers, blocks, marked);
            if (!stack.PassPriority(GoldfishStackPilot.TurnStep.FirstStrikeDamage))
            {
                return;
            }
            if (defender.Loss is not null)
            {
                stack.PassPriority(GoldfishStackPilot.TurnStep.CombatDamage);
                return;
            }
            Refresh(attacker, attackers);
            Refresh(defender, blockers);
            SelectDamageStep(attackers, first: false);
            SelectDamageStep(blockers, first: false);
        }
        DealDamage(game, attacker, defender, attackers, blockers, blocks, marked);
        stack?.PassPriority(GoldfishStackPilot.TurnStep.CombatDamage);
    }

    // Declaring an attack is enough to keep both subsequent steps, even with no living defender.
    private static void PassDamageWithoutDefender(GoldfishStackPilot stack, Fighter[] attackers)
    {
        if (attackers.Any(f => !f.Permanent.Removed && f.StrikesEarly)
            && !stack.PassPriority(GoldfishStackPilot.TurnStep.FirstStrikeDamage))
        {
            return;
        }
        stack.PassPriority(GoldfishStackPilot.TurnStep.CombatDamage);
    }

    private static bool HasStrikeCombat(Fighter[] attackers, Fighter[] blockers, ReadOnlySpan<int> blocks)
    {
        static bool Strikes(Fighter fighter) => !fighter.Permanent.Removed && fighter.StrikesEarly;

        for (int i = 0; i < attackers.Length; i++)
        {
            if (Strikes(attackers[i]) || blocks[i] >= 0 && Strikes(blockers[blocks[i]]))
            {
                return true;
            }
        }
        return false;
    }

    private static void SelectDamageStep(Fighter[] fighters, bool first)
    {
        for (int i = 0; i < fighters.Length; i++)
        {
            if (!fighters[i].DoubleStrike && first != fighters[i].FirstStrike)
            {
                fighters[i] = fighters[i] with { Power = 0 };
            }
        }
    }

    // A blocker leaving combat does not make the attacker unblocked. Keep each original index.
    private static void Refresh(Seat seat, Fighter[] fighters)
    {
        var stats = new GoldfishEffects.BoardStats(seat.Player);
        for (int i = 0; i < fighters.Length; i++)
        {
            fighters[i] = ReadFighter(seat.Player, stats, fighters[i].Permanent);
        }
    }

    /// <summary>Snapshots the chosen creatures and orders them by combat power.</summary>
    private static Fighter[] Fighters(Seat seat, IEnumerable<Permanent> board)
    {
        var stats = new GoldfishEffects.BoardStats(seat.Player);
        return board.Select(creature => ReadFighter(seat.Player, stats, creature)).OrderByDescending(creature => creature.CombatPower).ToArray();
    }

    /// <summary>Collects the defender's currently eligible blockers with their combat characteristics.</summary>
    private static Fighter[] Blockers(Seat seat)
    {
        var stats = new GoldfishEffects.BoardStats(seat.Player);
        return seat.Player.Board.Where(creature => creature.Creature && !creature.Tapped)
            .Select(creature => ReadFighter(seat.Player, stats, creature)).ToArray();
    }

    /// <summary>Reads a permanent's effective stats and combat abilities for the current damage calculation.</summary>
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

        var strike = player.Driver is Seat { Game.StackPilot: not null } ? creature.Card.OracleText : null;
        return new Fighter(creature, Math.Max(0, stats.Power(creature)),
            stats.Toughness(creature), infect, toxic, lifelink, stats.HasFlying(creature), deathtouch, indestructible,
            strike == "First strike", strike == "Double strike");
    }

    /// <summary>Checks whether an opposing blocker can engage the attacker without an unfavorable exchange.</summary>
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

    /// <summary>Tests whether a combatant can kill its opponent and survive the return damage.</summary>
    private static bool SafeKill(Fighter attacker, Fighter blocker)
    {
        if (!CanBlock(attacker, blocker) || blocker.CombatPower < attacker.Toughness)
        {
            return false;
        }
        if (blocker.StrikesEarly && blocker.Power >= attacker.Toughness)
        {
            return !attacker.StrikesEarly || attacker.Power < blocker.Toughness;
        }
        return attacker.CombatPower < blocker.Toughness;
    }

    /// <summary>Checks the relevant blocking restrictions and evasion abilities.</summary>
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

    /// <summary>Returns commander damage this attacker has already dealt to the defender.</summary>
    private static int PriorDamage(Seat attacker, Seat defender, Fighter fighter) =>
        defender.CommanderDamage?.GetValueOrDefault((attacker.Position, fighter.Permanent.Id)) ?? 0;

    /// <summary>Checks whether the combatant represents a commander for its controlling seat.</summary>
    private static bool IsCommander(Seat attacker, Fighter fighter) =>
        attacker.Player.IsCommander(fighter.Permanent.Id);

    /// <summary>Estimates whether the assigned attacks and blocks can eliminate the defending seat.</summary>
    private static bool Lethal(Seat attacker, Seat defender, Fighter[] attackers, Fighter[] blockers, ReadOnlySpan<int> blocks)
    {
        int life = 0;
        int lifeGain = 0;
        int poison = defender.Poison;
        for (int i = 0; i < attackers.Length; i++)
        {
            Fighter fighter = attackers[i];
            // A defender must consider both hits before deciding whether to block.
            int playerDamage = blocks[i] < 0 ? fighter.CombatPower : fighter.Power;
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

    /// <summary>Pairs eligible blockers with attackers according to the table combat policy.</summary>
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

    /// <summary>Applies combat damage, life gain, and simultaneous creature deaths.</summary>
    private static void DealDamage(TableGame game, Seat attacker, Seat defender, Fighter[] attackers, Fighter[] blockers,
        ReadOnlySpan<int> blocks, Dictionary<Permanent, int>? marked)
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

                    if (ReceiveDamage(defender.Player, fighter, blocker, assigned, marked))
                    {
                        (defendingDeaths ??= []).Add(blocker.Permanent);
                    }
                    if (ReceiveDamage(attacker.Player, blocker, fighter, blocker.Power, marked))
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
            attacker.Player.CombatSpock(fighter.Permanent, playerDamage, defender.Position);
            defender.Player.DamagedDoctor();
            if (IsCommander(attacker, fighter))
            {
                int total = PriorDamage(attacker, defender, fighter) + playerDamage;
                (defender.CommanderDamage ??= new())[(attacker.Position, fighter.Permanent.Id)] = total;
                commanderLethal |= total >= PodRules.CommanderDamage;
            }
        }

        game.ResolveCombat(attacker, defender, damage, lifeGain, defenderLifeGain, commanderLethal, attackingDeaths, defendingDeaths);
    }

    /// <summary>Applies the modeled damage effects and determines whether the target creature dies.</summary>
    private static bool ReceiveDamage(GoldfishPlayer targetPlayer, Fighter source, Fighter target, int damage,
        Dictionary<Permanent, int>? marked)
    {
        if (source.Infect)
        {
            GoldfishEffects.AddPowerCounters(targetPlayer, target.Permanent, -damage);
        }
        else if (marked is not null && damage > 0)
        {
            damage += marked.GetValueOrDefault(target.Permanent);
            marked[target.Permanent] = damage;
        }
        return source.DealsLethalDamage(target, damage);
    }
}
