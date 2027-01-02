using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;
using Seat = DeckFlow.Core.Goldfish.TableGame.Seat;

namespace DeckFlow.Core.Goldfish;

/// <summary>Declares table attackers, assigns opposing blockers, and resolves combat damage.</summary>
internal static class TableCombat
{
    /// <summary>Captures one combatant and its current characteristics for the combat calculation.</summary>
    private readonly record struct Fighter(GoldfishPlayer Owner, Permanent Permanent, int Power, int Toughness, bool Infect, int Toxic,
        bool Lifelink, bool Flying, bool Deathtouch, bool Indestructible, bool FirstStrike, bool DoubleStrike)
    {
        internal bool InCombat => !Permanent.Removed && Permanent.Creature && !Owner.IsPhasedOut(Permanent);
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

    /// <summary>Forecast combat using the current creatures and the table's actual block policy.</summary>
    internal static bool CanAttackForLethal(Seat attacker)
    {
        var player = attacker.Player;
        var attackers = Fighters(attacker, player.Board.Where(player.CanDeclareAttacker));
        if (attackers.Length == 0)
        {
            return false;
        }
        Span<int> blocks = attackers.Length <= 128 ? stackalloc int[attackers.Length] : new int[attackers.Length];
        return FindLethalDefender(attacker.Game, attacker, attackers, blocks, out _) is not null;
    }

    private static Seat? FindLethalDefender(TableGame game, Seat attacker, Fighter[] attackers, Span<int> blocks,
        out Fighter[] blockers)
    {
        Seat? defender = null;
        blockers = [];
        int start = Array.IndexOf(game.Order, attacker.Position);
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
            }
        }

        return defender;
    }

    /// <summary>Chooses a defender and resolves combat from declaration through damage.</summary>
    internal static void Attack(TableGame game, Seat attacker, Permanent[] ready)
    {
        Combat(game, attacker, ready);
        if (!game.Finished && attacker.Loss is null)
        {
            attacker.Player.EndAttackEntries(game.StackPilot);
        }
    }

    private static void Combat(TableGame game, Seat attacker, Permanent[] ready)
    {
        Fighter[] attackers = Fighters(attacker, ready);
        Span<int> blocks = attackers.Length <= 128 ? stackalloc int[attackers.Length] : new int[attackers.Length];
        Seat? defender = FindLethalDefender(game, attacker, attackers, blocks, out var blockers);
        bool lethal = defender is not null;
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

        var entries = attacker.Player.AttackEntries(declared);
        // Declaration triggers even if an individual attack effect eliminates the defender.
        if (declared.Count != 0)
        {
            attacker.Player.Fire(Trigger.TeamAttack);
        }
        foreach (Permanent creature in declared)
        {
            attacker.Player.FireAttackTriggers(creature, defender.Position);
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

        var stillAttacking = declared.ToHashSet();
        if (!TableGame.AnswerAttackingCreatures(defender, attacker, stillAttacking, entries))
        {
            return;
        }
        if (!game.Finished && stack is not null && attacker.Loss is not null)
        {
            if (stack.PassPriority(GoldfishStackPilot.TurnStep.DeclareBlockers))
            {
                stack.PassPriority(GoldfishStackPilot.TurnStep.CombatDamage);
            }
            return;
        }
        if (game.Finished || attacker.Loss is not null || (defender.Loss is not null && stack is null))
        {
            return;
        }

        attackers = Fighters(attacker, attacker.Player.Board.Where(stillAttacking.Contains));
        if (stack is not null && defender.Loss is not null)
        {
            if (stack.PassPriority(GoldfishStackPilot.TurnStep.DeclareBlockers))
            {
                PassEmptyDamageSteps(stack, attacker.Loss is null && attackers.Any(Strikes));
            }
            return;
        }
        blockers = Blockers(defender);
        blocks = attackers.Length <= blocks.Length ? blocks[..attackers.Length] : new int[attackers.Length];
        AssignBlocks(attacker, defender, attackers, blockers, blocks);
        bool threatensLethal = Lethal(attacker, defender, attackers, blockers, blocks);
        if (stack is not null)
        {
            int bounces = threatensLethal ? stack.CombatBounces(defender, attackers.Length).Count : 0;
            bool passed = bounces > 0
                ? DefendWithBounce(stack, attacker, defender, attackers, blockers, blocks, bounces)
                : stack.PassPriority(GoldfishStackPilot.TurnStep.DeclareBlockers);
            if (!passed)
            {
                return;
            }
            if (attacker.Loss is not null || defender.Loss is not null)
            {
                // A declared blocker stays in combat even when its attacker leaves (509.1g).
                bool strikes = attacker.Loss is null && attackers.Any(Strikes)
                    || defender.Loss is null && HasStrikeBlocker(blockers, blocks);
                PassEmptyDamageSteps(stack, strikes);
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

        if (stack is not null && HasStrikeCombat(attackers, blockers, blocks))
        {
            // Strike abilities are static in the supported profiles. Keep the same combatants across steps.
            SelectDamageStep(attackers, first: true);
            SelectDamageStep(blockers, first: true);
            DealDamage(game, attacker, defender, attackers, blockers, blocks);
            if (!stack.PassPriority(GoldfishStackPilot.TurnStep.FirstStrikeDamage))
            {
                return;
            }
            if (attacker.Loss is not null || defender.Loss is not null)
            {
                stack.PassPriority(GoldfishStackPilot.TurnStep.CombatDamage);
                return;
            }
            Refresh(attacker, attackers);
            Refresh(defender, blockers);
            SelectDamageStep(attackers, first: false);
            SelectDamageStep(blockers, first: false);
        }
        DealDamage(game, attacker, defender, attackers, blockers, blocks);
        stack?.PassPriority(GoldfishStackPilot.TurnStep.CombatDamage);
    }

    // Once attackers are declared, players receive priority even if no one can deal damage.
    private static void PassEmptyDamageSteps(GoldfishStackPilot stack, bool strikes)
    {
        if (strikes && !stack.PassPriority(GoldfishStackPilot.TurnStep.FirstStrikeDamage))
        {
            return;
        }
        stack.PassPriority(GoldfishStackPilot.TurnStep.CombatDamage);
    }

    private static bool Strikes(Fighter fighter) => fighter.InCombat && fighter.StrikesEarly;

    private static bool HasStrikeCombat(Fighter[] attackers, Fighter[] blockers, ReadOnlySpan<int> blocks) =>
        attackers.Any(Strikes) || HasStrikeBlocker(blockers, blocks);

    private static bool HasStrikeBlocker(Fighter[] blockers, ReadOnlySpan<int> blocks)
    {
        foreach (int index in blocks)
        {
            if (index >= 0 && Strikes(blockers[index]))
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
        return seat.Player.Board.Where(creature => creature.Creature && !creature.Tapped && !creature.Card.CannotBlock)
            .Select(creature => ReadFighter(seat.Player, stats, creature)).ToArray();
    }

    /// <summary>Reads a permanent's effective stats and combat abilities for the current damage calculation.</summary>
    private static Fighter ReadFighter(GoldfishPlayer player, GoldfishEffects.BoardStats stats, Permanent creature)
    {
        bool firstStrike = false;
        bool doubleStrike = false;
        bool infect = false;
        bool lifelink = false;
        bool deathtouch = false;
        bool indestructible = TableProtection.IsIndestructible(player, creature);
        int toxic = 0;
        foreach (Effect effect in creature.Card.Effects)
        {
            if (creature.IsActive(effect))
            {
                firstStrike |= effect.Kind == EffectKind.FirstStrike;
                doubleStrike |= effect.Kind == EffectKind.DoubleStrike;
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

        bool splitDamage = player.Driver is Seat { Game.StackPilot: not null };
        // Legacy combat has a single damage step. Keep its estimate local to combat.
        int power = Math.Max(0, stats.Power(creature));
        if (!splitDamage && creature.TemporaryDoubleStrike)
        {
            power *= 2;
        }
        return new Fighter(player, creature, power,
            stats.Toughness(creature), infect, toxic, lifelink, stats.HasFlying(creature), deathtouch, indestructible,
            splitDamage && firstStrike, splitDamage && (doubleStrike || creature.TemporaryDoubleStrike));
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

    // Infect changes the result of damage, but commander damage still uses the full amount dealt.
    private static bool CommanderLethal(Seat attacker, Seat defender, Fighter fighter, int damage) =>
        damage > 0 && IsCommander(attacker, fighter)
        && PriorDamage(attacker, defender, fighter) + damage >= PodRules.CommanderDamage;

    private static bool DefendWithBounce(GoldfishStackPilot stack, Seat attacker, Seat defender, Fighter[] attackers,
        Fighter[] blockers, Span<int> blocks, int bounces)
    {
        if (blocks.ContainsAnyExcept(-1))
        {
            PlanBlocksWithBounce(attacker, defender, attackers, blockers, blocks, bounces);
        }

        var declared = blocks.ToArray();
        return stack.PassBlockers(defender, () =>
        {
            // Priority can return after a counter, a bounce, or a trigger that changes the battlefield.
            if (attacker.Loss is not null)
            {
                return null;
            }
            Refresh(attacker, attackers);
            Refresh(defender, blockers);
            return ChooseBounce(attacker, defender, attackers, blockers, declared);
        });
    }

    // Extend the best forecast one payable spell at a time. Reassign blockers only while planning.
    // Keep the original combatant indices so no hypothetical zone change touches the live game.
    private static void PlanBlocksWithBounce(Seat attacker, Seat defender, Fighter[] attackers, Fighter[] blockers,
        Span<int> blocks, int bounces)
    {
        var omitted = new bool[attackers.Length];
        Bounced bounced = default;
        var byPower = Comparer<Fighter>.Create(static (a, b) => b.CombatPower.CompareTo(a.CombatPower));
        for (int step = 1; step <= bounces; step++)
        {
            int remaining = attackers.Length - step;
            var order = new int[remaining];
            var projected = new Fighter[remaining];
            var trial = new int[remaining];
            int pick = -1;
            (int Commanders, int Poison, double Life) best = default;
            int bestCost = int.MaxValue;
            for (int omit = 0; omit < attackers.Length; omit++)
            {
                var creature = attackers[omit].Permanent;
                if (omitted[omit] || !GoldfishStackPilot.CanBounce(attacker, creature, defender))
                {
                    continue;
                }

                int count = 0;
                var lost = bounced.Add(creature);
                for (int i = 0; i < attackers.Length; i++)
                {
                    if (i == omit || omitted[i])
                    {
                        continue;
                    }
                    order[count] = i;
                    projected[count++] = AfterBounce(attackers[i], lost);
                }
                Array.Sort(projected, order, byPower);
                AssignBlocks(attacker, defender, projected, blockers, trial);
                var exposure = LossExposure(attacker, defender, projected, blockers, trial);
                int cost = BlockCost(projected, blockers, trial);
                if (pick >= 0 && (exposure.CompareTo(best) > 0 || exposure == best && cost >= bestCost))
                {
                    continue;
                }

                pick = omit;
                best = exposure;
                bestCost = cost;
                if (exposure == default)
                {
                    blocks.Fill(-1);
                    for (int i = 0; i < trial.Length; i++)
                    {
                        blocks[order[i]] = trial[i];
                    }
                    if (cost == 0)
                    {
                        return;
                    }
                }
            }

            if (pick < 0 || best == default)
            {
                return;
            }
            omitted[pick] = true;
            bounced = bounced.Add(attackers[pick].Permanent);
        }
    }

    // Every omitted attacker is a creature. Split the set so each attacker is counted only once.
    private readonly record struct Bounced(int Artifacts, int Others)
    {
        internal Bounced Add(Permanent creature) =>
            creature.Artifact ? new(Artifacts + 1, Others) : new(Artifacts, Others + 1);

        internal int Count(GoldfishScalingToken token) =>
            (token.Counts(CardType.Artifact | CardType.Creature) ? Artifacts : 0)
            + (token.Counts(CardType.Creature) ? Others : 0);
    }

    private static Fighter AfterBounce(Fighter fighter, Bounced bounced)
    {
        int loss = fighter.Permanent.Card.ScalingToken is { } token ? bounced.Count(token) : 0;
        return loss == 0 ? fighter : fighter with
        {
            Power = Math.Max(0, fighter.Power - loss),
            Toughness = fighter.Toughness - loss,
        };
    }

    // Score the actual targets the same way as the forecast, independent of battlefield order.
    private static int BlockCost(Fighter[] attackers, Fighter[] blockers, ReadOnlySpan<int> blocks, Bounced bounced = default)
    {
        int cost = 0;
        for (int i = 0; i < blocks.Length; i++)
        {
            if (blocks[i] >= 0 && attackers[i].InCombat && blockers[blocks[i]].InCombat
                && !SafeKill(AfterBounce(attackers[i], bounced), blockers[blocks[i]]))
            {
                cost++;
            }
        }
        return cost;
    }

    // When several answers are necessary, reduce lethal damage with each one.
    private static GoldfishStackPilot.Aim? ChooseBounce(Seat attacker, Seat defender, Fighter[] attackers, Fighter[] blockers,
        ReadOnlySpan<int> blocks)
    {
        var best = LossExposure(attacker, defender, attackers, blockers, blocks);
        if (best == default)
        {
            return null;
        }
        GoldfishStackPilot.Aim? choice = null;
        int bestCost = int.MaxValue;
        for (int i = 0; i < attackers.Length; i++)
        {
            if (blocks[i] >= 0 || !GoldfishStackPilot.CanBounce(attacker, attackers[i].Permanent, defender))
            {
                continue;
            }
            var exposure = LossExposure(attacker, defender, attackers, blockers, blocks, omitted: i);
            int cost = BlockCost(attackers, blockers, blocks, default(Bounced).Add(attackers[i].Permanent));
            if (exposure.CompareTo(best) < 0 || choice.HasValue && exposure == best && cost < bestCost)
            {
                choice = new(attacker, attackers[i].Permanent);
                best = exposure;
                bestCost = cost;
                if (best == default && cost == 0)
                {
                    break;
                }
            }
        }
        return choice;
    }

    private static bool Lethal(Seat attacker, Seat defender, Fighter[] attackers, Fighter[] blockers,
        ReadOnlySpan<int> blocks) => LossExposure(attacker, defender, attackers, blockers, blocks) != default;

    // Zero in all three fields means the defender survives. Count lethal commanders separately.
    private static (int Commanders, int Poison, double Life) LossExposure(Seat attacker, Seat defender, Fighter[] attackers,
        Fighter[] blockers, ReadOnlySpan<int> blocks, int omitted = -1)
    {
        int commanders = 0;
        int life = 0;
        int lifeGain = 0;
        int poison = defender.Poison;
        var bounced = omitted < 0 ? default : default(Bounced).Add(attackers[omitted].Permanent);
        for (int i = 0; i < attackers.Length; i++)
        {
            if (i == omitted || !attackers[i].InCombat)
            {
                continue;
            }
            Fighter fighter = AfterBounce(attackers[i], bounced);
            // A defender must consider both hits before deciding whether to block.
            int playerDamage = blocks[i] < 0 || !blockers[blocks[i]].InCombat ? fighter.CombatPower : fighter.Power;
            if (blocks[i] >= 0)
            {
                Fighter blocker = blockers[blocks[i]];
                if (blocker.InCombat)
                {
                    playerDamage -= fighter.DamageToBlocker(blocker);
                }
                else if (!fighter.Permanent.HasTrample)
                {
                    playerDamage = 0;
                }
                if (blocker.InCombat && blocker.Lifelink)
                {
                    lifeGain += blocker.Power;
                }
            }

            life += fighter.LifeDamage(playerDamage);
            poison += fighter.Poison(playerDamage);
            if (CommanderLethal(attacker, defender, fighter, playerDamage))
            {
                commanders++;
            }
        }

        return (commanders, Math.Max(0, poison - PodRules.LethalPoison + 1),
            Math.Max(0, life - Math.Ceiling(defender.Life + lifeGain) + 1));
    }

    // Reserve blocks against each lethal total before spending creatures on favorable trades.
    private static int ReserveBlocks(Seat attacker, Seat defender, Fighter[] attackers, Fighter[] blockers,
        Span<int> blocks, Span<bool> used)
    {
        double life = defender.Life;
        int poison = defender.Poison;
        foreach (var fighter in attackers)
        {
            life -= fighter.LifeDamage(fighter.CombatPower);
            poison += fighter.Poison(fighter.CombatPower);
        }

        int reserved = 0;
        // Match the ranking in LossExposure. Otherwise an early block on a large attacker
        // can force a bounce on a small infect creature and hide a survivable defense.
        for (int pass = 0; pass < 3 && reserved < blockers.Length; pass++)
        {
            for (int i = 0; i < attackers.Length && reserved < blockers.Length; i++)
            {
                var fighter = attackers[i];
                int damage = fighter.LifeDamage(fighter.CombatPower);
                int counters = fighter.Poison(fighter.CombatPower);
                bool urgent = pass switch
                {
                    0 => CommanderLethal(attacker, defender, fighter, fighter.CombatPower),
                    1 => counters > 0 && poison >= PodRules.LethalPoison,
                    _ => damage > 0 && life <= 0,
                };
                if (!urgent || blocks[i] >= 0)
                {
                    continue;
                }

                int best = PickBlocker(fighter, blockers, used, attackers, blocks);
                if (best < 0)
                {
                    continue;
                }

                blocks[i] = best;
                used[best] = true;
                reserved++;
                int spill = Math.Max(0, fighter.CombatPower - fighter.DamageToBlocker(blockers[best]));
                life += damage - fighter.LifeDamage(spill);
                poison -= counters - fighter.Poison(spill);
            }
        }
        return reserved;
    }

    private static int PickBlocker(Fighter attacker, Fighter[] blockers, ReadOnlySpan<bool> used,
        Fighter[] attackers, ReadOnlySpan<int> blocks)
    {
        bool needFlight = false;
        for (int i = 0; !attacker.Flying && i < attackers.Length; i++)
        {
            if (blocks[i] < 0 && attackers[i].Flying && !attackers[i].Permanent.Card.HasOtherEvasion)
            {
                needFlight = true;
                break;
            }
        }

        // Stop trample damage first. Among equivalent blocks, save flying or reach for a flyer.
        int best = -1;
        (int Absorbed, bool SavesFlight, bool Safe, int SparePower) bestRank = default;
        for (int i = 0; i < blockers.Length; i++)
        {
            var blocker = blockers[i];
            if (used[i] || !CanBlock(attacker, blocker))
            {
                continue;
            }
            bool savesFlight = !needFlight || !(blocker.Flying || blocker.Permanent.Card.HasReach);
            bool safe = SafeKill(attacker, blocker);
            var rank = (attacker.DamageToBlocker(blocker), savesFlight, safe, safe ? 0 : -blocker.Power);
            if (best < 0 || rank.CompareTo(bestRank) > 0)
            {
                best = i;
                bestRank = rank;
            }
        }
        return best;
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
        if (attacker.Game.StackPilot is not null)
        {
            remaining -= ReserveBlocks(attacker, defender, attackers, blockers, blocks, used);
        }
        for (int i = 0; i < attackers.Length && remaining > 0; i++)
        {
            if (blocks[i] >= 0)
            {
                continue;
            }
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
            if (!fighter.InCombat)
            {
                continue;
            }

            int playerDamage = fighter.Power;
            if (blocks[i] >= 0)
            {
                Fighter blocker = blockers[blocks[i]];
                if (blocker.InCombat)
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

                    if (ReceiveDamage(attacker.Player, defender.Player, fighter, blocker, assigned, game.StackPilot))
                    {
                        (defendingDeaths ??= []).Add(blocker.Permanent);
                    }
                    if (ReceiveDamage(defender.Player, attacker.Player, blocker, fighter, blocker.Power, game.StackPilot))
                    {
                        (attackingDeaths ??= []).Add(fighter.Permanent);
                    }
                }

                if (!fighter.Permanent.HasTrample)
                {
                    playerDamage = 0;
                }
            }

            if (playerDamage <= 0 || defender.ProtectedUntilUntap)
            {
                continue;
            }

            if (fighter.Lifelink)
            {
                lifeGain += playerDamage;
            }
            damage += fighter.LifeDamage(playerDamage);
            defender.Poison += fighter.Poison(playerDamage);
            attacker.Player.QueueCombatDamage(fighter.Permanent, playerDamage, defender.Position);
            defender.Player.QueueCombatDamageTaken();
            if (IsCommander(attacker, fighter))
            {
                int total = PriorDamage(attacker, defender, fighter) + playerDamage;
                (defender.CommanderDamage ??= new())[(attacker.Position, fighter.Permanent.Id)] = total;
                commanderLethal |= total >= PodRules.CommanderDamage;
            }
        }

        game.ResolveCombat(attacker, defender, damage, lifeGain, defenderLifeGain, commanderLethal, attackingDeaths, defendingDeaths);
    }

    // Continuous effects may change toughness between damage and a later priority window.
    // Power-based noncombat damage retains the source's infect, lifelink and deathtouch.
    internal static void DealDamageByPower(GoldfishPlayer controller, Permanent source)
    {
        int damage = GoldfishEffects.Power(controller, source);
        if (damage <= 0)
        {
            return;
        }

        var driver = controller.Driver;
        var table = (driver as Seat)?.Game;
        using var deferred = table?.DeferTriggers();
        var dealer = ReadFighter(controller, new GoldfishEffects.BoardStats(controller), source);
        IEnumerable<GoldfishPlayer> players = table is null
            ? [controller] : table.Seats.Where(seat => seat.Loss is null).Select(seat => seat.Player);
        var losses = new List<(GoldfishPlayer Owner, List<Permanent> Victims)>();
        int recipients = driver.LivingOpponents;
        foreach (var player in players)
        {
            var stats = new GoldfishEffects.BoardStats(player);
            List<Permanent>? victims = null;
            foreach (var creature in player.Board)
            {
                if (creature == source || !creature.Creature || creature.Removed)
                {
                    continue;
                }
                recipients++;
                var target = ReadFighter(player, stats, creature);
                if (ReceiveDamage(controller, player, dealer, target, damage, table?.StackPilot))
                {
                    (victims ??= []).Add(creature);
                }
            }
            if (victims is not null)
            {
                losses.Add((player, victims));
            }
        }

        if (dealer.Lifelink && recipients > 0)
        {
            controller.GainLife((int)Math.Min(int.MaxValue, (long)damage * recipients));
        }
        if (dealer.Infect)
        {
            driver.PoisonOpponents(damage);
        }
        else
        {
            driver.DrainOpponents(false, damage, null);
        }
        foreach (var (owner, victims) in losses)
        {
            owner.QueueCreatureDeaths(victims);
        }
        foreach (var (owner, victims) in losses)
        {
            owner.PutInGraveyard(victims);
        }
        if (table is null)
        {
            controller.ResolveTriggers();
        }
        if (dealer.Infect)
        {
            driver.ResolvePoisonOutcome();
        }
    }

    internal static void DamagePermanent(GoldfishPlayer controller, Permanent source, GoldfishPlayer owner, Permanent victim, int damage)
    {
        var dealer = ReadFighter(controller, new GoldfishEffects.BoardStats(controller), source);
        bool walker = victim.Card.IsPlaneswalker && !victim.AnimatedByCounterEquipment;
        if (walker)
        {
            victim.LoyaltyCounters = Math.Max(0, victim.LoyaltyCounters - damage);
        }
        bool lethal = victim.Creature && ReceiveDamage(controller, owner, dealer,
            ReadFighter(owner, new GoldfishEffects.BoardStats(owner), victim), damage, (controller.Driver as Seat)?.Game.StackPilot);
        if (dealer.Lifelink)
        {
            controller.GainLife(damage);
        }
        if (!victim.Removed && (lethal || walker && victim.LoyaltyCounters == 0))
        {
            owner.Remove(victim);
        }
    }

    internal static void DamageOtherOpponents(Seat seat, Permanent source, int amount, int? defender)
    {
        var dealer = ReadFighter(seat.Player, new GoldfishEffects.BoardStats(seat.Player), source);
        List<TableGame.LifeChange> changes = [];
        int gain = 0;
        foreach (var rival in seat.Game.Seats)
        {
            if (rival == seat || rival.Position == defender || rival.Loss is not null || rival.ProtectedUntilUntap)
            {
                continue;
            }
            if (dealer.Infect)
            {
                rival.Poison += amount;
            }
            else
            {
                changes.Add(new(rival.Position, -amount, seat.Position, TableLossCause.Drain));
            }
            if (dealer.Lifelink)
            {
                gain += amount;
            }
        }
        if (gain > 0)
        {
            changes.Add(new(seat.Position, gain, seat.Position, TableLossCause.Drain));
        }
        seat.Game.ApplyLifeBatch(changes.ToArray());
    }

    internal static bool HasLethalDamage(GoldfishPlayer player, Permanent permanent, int damage)
    {
        var fighter = ReadFighter(player, new GoldfishEffects.BoardStats(player), permanent);
        return fighter.Toughness <= 0 || !fighter.Indestructible && damage >= fighter.Toughness;
    }

    /// <summary>Applies the modeled damage effects and determines whether the target creature dies.</summary>
    private static bool ReceiveDamage(GoldfishPlayer controller, GoldfishPlayer targetPlayer, Fighter source, Fighter target,
        int damage, GoldfishStackPilot? stack)
    {
        if (source.Infect)
        {
            GoldfishEffects.AddPowerCounters(targetPlayer, target.Permanent, -damage, counterPlacer: controller);
        }
        else if (damage > 0)
        {
            damage = stack is null ? (target.Permanent.LegacyDamage += damage)
                : stack.MarkDamage(target.Permanent, damage);
        }
        return source.DealsLethalDamage(target, damage);
    }
}
