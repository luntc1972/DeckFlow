using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishStatistics;
using RivalAnswer = DeckFlow.Core.Goldfish.GoldfishRival.Answer;
using PlayerAnswer = DeckFlow.Core.Goldfish.GoldfishCard.Answer;

namespace DeckFlow.Core.Goldfish;

/// <summary>Runs one pilot against the goldfish model's abstract opponents.</summary>
internal sealed class GoldfishGame : IGoldfishDriver
{
    private readonly int _playerSeat;
    private readonly GoldfishPlayer? _player;
    private readonly GoldfishWipeProbe? _wipeProbe;
    private readonly GoldfishChooser? _chooser;
    private int _ownTurns;

    /// <summary>Initializes the pilot, opponent profiles, and deterministic game streams.</summary>
    internal GoldfishGame(
        GoldfishDeck? deck, PodProfile? profile, int seed, int game, GoldfishStatistics? statistics,
        GoldfishScript? script = null, int rivalDelay = 0, IReadOnlyList<PodProfile>? lineup = null,
        GoldfishHealthRecorder? health = null, bool playLeftovers = false, GoldfishWipeProbe? wipeProbe = null, GoldfishChooser? chooser = null,
        bool useStack = false)
    {
        RivalDelay = rivalDelay;
        Statistics = statistics;
        _health = health;
        _wipeProbe = wipeProbe;
        _chooser = chooser;
        Random policy = PodRules.Stream(seed, game, PodRules.PolicyStream);
        _playerSeat = script?.PlayerSeat ?? policy.Next(PodRules.Rivals + 1);
        Rivals = new GoldfishRival[PodRules.Rivals];
        for (int i = 0; i < Rivals.Length; i++)
        {
            Rivals[i] = new GoldfishRival(lineup?[i] ?? profile, PodRules.Stream(seed, game, i + PodRules.FirstRivalStream), i, script, rivalDelay);
        }

        _player = deck is null ? null : new GoldfishPlayer(this, deck, PodRules.Stream(seed, game, PodRules.DeckStream), policy,
            PodRules.StreamSeed(seed, game, PodRules.ApproximationStream), script,
            triggers: useStack ? new GoldfishTriggerQueue(this) : null,
            health: health, playLeftovers: playLeftovers, chooser: chooser)
        {
            SlotAccess = statistics is { TracksSlotAccess: true } ? statistics : null,
        };
    }

    private readonly GoldfishHealthRecorder? _health;

    internal int RivalDelay { get; }
    internal GoldfishStatistics? Statistics { get; }
    internal GoldfishRival[] Rivals { get; }
    int IGoldfishDriver.OwnTurns => _ownTurns;
    int IGoldfishDriver.LivingOpponents => HasActiveOpponents ? Rivals.Count(rival => rival.Alive) : 0;
    bool IGoldfishDriver.HasPoisonedOpponent => Rivals.Any(rival => rival.Alive && rival.Poison > 0);

    private bool HasActiveOpponents => Rivals[0].Profile is not null;
    internal GoldfishPlayer? Player => _player;
    internal int Turn { get; private set; }
    internal double Life { get; set; } = PodRules.StartingLife;
    internal Outcome Result { get; set; }
    internal PodArchetype? LosingOpponent { get; private set; }
    internal int SyntheticCounterAttempts { get; private set; }
    internal string? StackStopReason { get; set; }
    internal bool Finished => Result != Outcome.None || StackStopReason is not null;

    int IGoldfishDriver.Turn => Turn;
    double IGoldfishDriver.Life => Life;
    bool IGoldfishDriver.Finished => Finished;

    bool IGoldfishDriver.ShouldHoldAnswers
    {
        get
        {
            foreach (GoldfishRival rival in Rivals)
            {
                if (rival.Alive && rival.Profile is { } profile && Turn >= profile.WinTurns.Mode + RivalDelay - 2)
                {
                    return true;
                }
            }

            return false;
        }
    }

    bool IGoldfishDriver.CanAttemptCombos => true;

    /// <summary>Records a loss when the pilot attempts to draw from an empty library.</summary>
    void IGoldfishDriver.EmptyLibrary() { }

    /// <summary>Updates the pilot's life, dispatches life-gain events, and optionally checks for a loss.</summary>
    void IGoldfishDriver.ChangeLife(double amount, bool checkForLoss)
    {
        Life += amount;
        if (amount > 0)
        {
            _player!.RecordModelLifeGain((int)amount);
            _player.QueueTrigger(Trigger.LifeGained, amount: (int)amount);
        }

        if (checkForLoss)
        {
            CheckLife();
        }
    }

    /// <summary>Increments the recorded commander removals for this game.</summary>
    void IGoldfishDriver.RecordCommanderRemoval()
    {
        if (Statistics is { } stats)
        {
            stats.CommanderRemovals++;
        }
    }

    bool IGoldfishDriver.RequiresCastProgress => false;
    bool IGoldfishDriver.KeepsReserveUntapped => false;
    /// <summary>Clears the pilot's mana pool as play moves to another phase or step.</summary>
    void IGoldfishDriver.SetMainPhase(bool active) => _player?.Mana.ClearFloating();
    /// <summary>Accepts the draw-phase callback without an additional abstract-opponent action.</summary>
    void IGoldfishDriver.AfterDraw() { }
    /// <summary>Accepts the interaction without assigning a concrete table target.</summary>
    bool IGoldfishDriver.ChooseInteraction(GoldfishCard card, ref TableRemoval.Target target, bool paidSweep) => true;
    /// <summary>Reports that the abstract game has no concrete table interactions.</summary>
    bool IGoldfishDriver.SupportsInteraction(GoldfishCard card) => false;
    /// <summary>Allows proactive spells while keeping held answers available for responses.</summary>
    bool IGoldfishDriver.CanPlay(GoldfishCard card) => card.SpellMode is { HasRemoval: true } mode
        ? !HasActiveOpponents && mode.Action == GoldfishSpellAction.Draw
        : !GoldfishPolicy.IsHeldAnswer(card);
    /// <summary>Checks whether the pilot may reserve mana for an abstract-game answer.</summary>
    bool IGoldfishDriver.CanReserveFor(GoldfishCard card, int amount, int available) =>
        GoldfishPolicy.IsHeldAnswer(card) && card.IsInstantSpeed && amount <= available - 2;

    /// <summary>Prioritizes a useful nonpermanent sweeper when the pilot has few creatures.</summary>
    int? IGoldfishDriver.InteractionScore(GoldfishCard card)
    {
        if (card.IsPermanent || !card.IsSweeper)
        {
            return null;
        }

        var owner = _player!;
        int losses = card.TableInteraction.SubtypeSweep is { } group
            ? owner.Board.Count(piece => group.CanDestroy(owner, piece, exclude: true))
            : owner.CreatureCount;
        return losses <= 1 && CanSweep ? 800 : 0;
    }

    /// <summary>Applies a supported board wipe to the abstract opposing boards.</summary>
    void IGoldfishDriver.ResolveSweep(GoldfishCard card)
    {
        if (!card.IsPermanent && card.IsSweeper && !Finished)
        {
            if (card.TableInteraction.SubtypeSweep is { } group)
            {
                // Rival pressure has no creature types, so use the complementary mode.
                SweepRivals();
                var owner = _player!;
                var dying = owner.Board.Where(piece => group.CanDestroy(owner, piece, exclude: true)).ToArray();
                if (dying.Length > 0)
                {
                    owner.RemoveCreatures(dying);
                }
                return;
            }
            Sweep();
        }
    }

    /// <summary>Adds poison to eligible living rivals and optionally requires them to have poison already.</summary>
    void IGoldfishDriver.PoisonOpponents(int amount, bool alreadyPoisoned)
    {
        foreach (var rival in Rivals)
        {
            if (rival.Alive && (!alreadyPoisoned || rival.Poison > 0))
            {
                rival.Poison += amount;
            }
        }
    }

    /// <summary>Checks whether poison has eliminated every remaining rival.</summary>
    void IGoldfishDriver.ResolvePoisonOutcome()
    {
        if (!Finished)
        {
            CheckOpponents(Outcome.Combat);
        }
    }

    int? IGoldfishDriver.ChooseDamageTarget()
    {
        int? target = null;
        for (int i = 0; i < Rivals.Length; i++)
        {
            if (Rivals[i].Alive && (target is null || Rivals[i].Life < Rivals[target.Value].Life))
            {
                target = i;
            }
        }
        return target;
    }

    void IGoldfishDriver.DealDamageAndGainLife(int target, int damage, int gain)
    {
        var rival = Rivals[target];
        if (!rival.Alive)
        {
            return;
        }
        rival.Life -= damage;
        _player!.QueueTrigger(Trigger.OpponentLifeLost, amount: damage);
        ((IGoldfishDriver)this).ChangeLife(gain, checkForLoss: false);
        CheckOpponents(Outcome.Drain);
    }

    /// <summary>Applies the requested life loss to one or all living rivals and checks for elimination.</summary>
    int? IGoldfishDriver.DrainOpponents(bool singleTarget, int amount, int? casterPosition)
    {
        return DrainRivals(singleTarget, amount, null);
    }

    internal int? DrainRivals(bool singleTarget, int amount, int? chosen)
    {
        GoldfishRival? target = null;
        if (chosen is int position)
        {
            target = Rivals[position];
        }
        else if (singleTarget)
        {
            foreach (GoldfishRival rival in Rivals)
            {
                if (rival.Alive && (target is null || rival.Life < target.Life))
                {
                    target = rival;
                }
            }

            if (target is null)
            {
                return null;
            }
        }

        int lost = 0;
        foreach (GoldfishRival rival in Rivals)
        {
            if (rival.Alive && (target is null || target == rival))
            {
                rival.Life -= amount;
                lost += amount;
                if (amount > 0)
                {
                    _player!.QueueTrigger(Trigger.OpponentLifeLost, amount: amount);
                }
            }
        }

        CheckOpponents(Outcome.Drain);
        return lost;
    }

    /// <summary>Gives the abstract rivals their modeled chance to stop the chosen combo pieces.</summary>
    bool IGoldfishDriver.ResolveComboPieces(ReadOnlySpan<int> pending, List<GoldfishPlayer.Permanent>? boardPieces, ReadOnlySpan<int> tapPieces)
    {
        var player = _player!;
        if (!player.CanChooseComboModes(pending, boardPieces))
        {
            return false;
        }

        if (player.SoloTriggers?.Solo is { } solo)
        {
            return ResolveSoloCombo(player, solo, pending, boardPieces ?? [], tapPieces);
        }

        // The abstract combo commits its player targets together. Creature targets
        // can depend on earlier spells resolving, so they are selected during the line.
        Span<int?> targets = stackalloc int?[pending.Length];
        for (int i = 0; i < pending.Length; i++)
        {
            if (!player.TrySelectPlayerTarget(player.Card(pending[i]), pending[i], out targets[i]))
            {
                return false;
            }
        }
        var boardTarget = boardPieces?.Find(piece => !piece.Land);
        int handTarget = -1;
        foreach (int id in pending)
        {
            if (player.Card(id).IsPermanent)
            {
                handTarget = id;
                break;
            }
        }

        // Abstract rivals get one answer to the line, after the first cast is committed.
        RivalAnswer Answer()
        {
            var response = Finished ? RivalAnswer.Blank : StopCombo(boardTarget is not null || handTarget >= 0);
            if (response == RivalAnswer.Removal)
            {
                _chooser?.Situation.Removed();
                if (boardTarget is not null)
                {
                    player.Remove(boardTarget);
                }
            }
            return response;
        }

        if (pending.IsEmpty)
        {
            return Answer() == RivalAnswer.Blank && !Finished;
        }

        var stopped = RivalAnswer.Blank;
        for (int i = 0; i < pending.Length && !Finished; i++)
        {
            int id = pending[i];
            var spell = player.AnnounceCast(player.Card(id), unavailable: tapPieces);
            int? target = targets[i];
            if (!player.TrySelectSpellTarget(spell, out var mode, boardPieces))
            {
                return false;
            }

            int x = player.TakeFromOrigin(id, unavailable: tapPieces, modeTarget: mode,
                playerTarget: target, announced: spell);
            if (i == 0)
            {
                stopped = Answer();
            }
            if ((stopped == RivalAnswer.Counterspell && i == 0)
                || !player.LegalPlayerTarget(spell, target) || !player.LegalSpellTarget(spell, mode))
            {
                TableGame.FinishAnsweredSpell(player, id);
                return false;
            }

            player.Resolve(id, modeTarget: mode, sweepX: x, playerTarget: target, announced: spell);
            if (stopped == RivalAnswer.Removal && boardTarget is null && id == handTarget
                && player.Board.Find(piece => piece.Id == id) is { } entering)
            {
                player.Remove(entering);
            }
            if ((stopped == RivalAnswer.Removal && (boardTarget is not null || id == handTarget))
                || boardPieces?.Exists(piece => piece.Removed) == true)
            {
                return false;
            }
            if (spell.IsPermanent)
            {
                if (player.Board.Find(piece => piece.Id == id && !piece.Removed) is not { } entered)
                {
                    return false;
                }
                (boardPieces ??= []).Add(entered);
            }
        }

        return !Finished;
    }

    private bool ResolveSoloCombo(GoldfishPlayer player, GoldfishTriggerQueue.SoloHost solo, ReadOnlySpan<int> pending,
        List<GoldfishPlayer.Permanent> pieces, ReadOnlySpan<int> tapPieces)
    {
        if (solo.Busy || Finished)
        {
            return false;
        }

        var line = new GoldfishTriggerQueue.SoloCombo(pending.ToArray(), tapPieces.ToArray());
        bool Intact() => !Finished && !pieces.Exists(piece => piece.Removed || !player.Board.Contains(piece)
            || (piece.Tapped && line.Unavailable.Contains(piece.Id)));

        // An abstract rival may use one answer for the line. Removal requires a live target,
        // so the first permanent may have to finish resolving before a window exists.
        bool RemovalWindow()
        {
            if (line.Answered || line.RemovalOffered || !HasActiveOpponents
                || pieces.Find(p => !p.Land && !TableProtection.IsActive(player, p)) is not { } target)
            {
                return true;
            }
            line.RemovalOffered = true;
            if (UseAnswer(RivalAnswer.Removal, PodRules.ComboRemovalChance))
            {
                line.Answered = true;
                solo.AttemptRemoval(target, line);
            }
            return Intact();
        }

        if (!Intact())
        {
            return false;
        }
        if (pending.IsEmpty)
        {
            return RemovalWindow();
        }

        for (int i = 0; i < pending.Length; i++)
        {
            // A draw/discard effect or response to an earlier spell can invalidate the rest of the line.
            foreach (int required in pending[i..])
            {
                if (!TableGame.ComboPieceAvailable(player, required))
                {
                    return false;
                }
            }

            int id = pending[i];
            var spell = player.Card(id);
            var remaining = TableGame.RemainingCost(player, pending[(i + 1)..]);
            GoldfishPlayer.GraveyardTarget? reanimation = null;
            var victim = spell.Ritual?.SacrificeCreature == true ? player.RitualSacrifice(protectedPieces: pieces) : null;
            if (!player.MayCast(id) || (spell.Ritual?.SacrificeCreature == true && victim is null)
                || !player.TrySelectSpellTarget(spell, out var mode, pieces)
                || !player.TrySelectPlayerTarget(spell, id, out var target)
                || !player.PrepareReanimation(spell, ref reanimation)
                || !player.PayCastCost(id, ref spell, mode ?? victim, player.CostToPay(id, out int tax), tax,
                    reserve: remaining, unavailable: tapPieces, effectLife: GoldfishPolicy.LifeLoss(player, id), persistentReserve: false))
            {
                return false;
            }

            spell = player.AnnounceCast(player.Mana.ApplyPaidSpellProtection(spell), reserve: remaining, unavailable: tapPieces);
            var cast = new GoldfishTriggerQueue.SoloSpell(id, spell, Charge: player.SunburstCharge(spell),
                Mode: mode, Reanimation: reanimation, PlayerTarget: target,
                Offered: line.Answered || line.CounterOffered, Combo: line);
            if (!solo.Cast(cast, reserve: remaining, ritualVictim: victim) || !Intact())
            {
                return false;
            }
            if (spell.IsPermanent)
            {
                if (player.Board.Find(p => p.Id == id && !p.Removed) is not { } entered)
                {
                    return false;
                }
                pieces.Add(entered);
            }
            if (!RemovalWindow())
            {
                return false;
            }
        }
        return true;
    }

    internal void RecordComboStop(bool removal)
    {
        if (Statistics is { } stats)
        {
            stats.Stopped++;
        }
        if (removal)
        {
            _chooser?.Situation.Removed();
        }
    }

    /// <summary>Records the pilot's victory by completing a modeled combo.</summary>
    void IGoldfishDriver.WinByCombo() => Result = Outcome.Combo;

    /// <summary>Checks whether the proposed attack could defeat an abstract rival.</summary>
    bool IGoldfishDriver.WouldAttackForLethal(GoldfishPlayer.Permanent permanent, int power) =>
        Rivals.Any(rival => rival.Alive && IsLethal(_player!, permanent, rival, power));

    /// <summary>Chooses rival targets and resolves the pilot's modeled combat damage.</summary>
    void IGoldfishDriver.Attack(GoldfishPlayer.Permanent[] attackers)
    {
        var player = _player!;
        var rivals = Rivals.Where(rival => rival.Alive).OrderBy(rival => rival.Life)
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
            if (!creature.Card.HasVigilance)
            {
                player.Tap(creature);
            }

            var target = soloTarget ?? rivals[targetIndex];
            targets[i] = target;
            int power = Math.Max(0, GoldfishEffects.Power(player, creature));
            if (player.HasCombatKeywords || creature.TemporaryDoubleStrike)
            {
                var (life, poison, _) = DamageEstimate(creature, power);
                assignedPower += life;
                assignedPoison += poison;
            }
            else
            {
                assignedPower += power;
            }

            if ((assignedPower >= target.Life || assignedPoison + target.Poison >= PodRules.LethalPoison)
                && targetIndex < rivals.Length - 1)
            {
                targetIndex++;
                assignedPower = 0;
                assignedPoison = 0;
            }
        }

        var entries = player.AttackEntries(attackers);
        // All attackers are declared together. A creature revealed by one cannot observe another.
        using (player.SoloTriggers?.DeferUntilRuleCompletes())
        {
            foreach (var creature in attackers)
            {
                if (Finished)
                {
                    return;
                }

                player.FireAttackTriggers(creature);
            }
        }

        List<(GoldfishPlayer.Permanent Token, GoldfishRival Target)>? extraAttackers = null;
        if (entries is not null)
        {
            foreach (var entry in entries)
            {
                if (Finished)
                {
                    return;
                }
                var defender = targets[entry.AttackerIndex];
                if (player.ResolveAttackEntry(entry.Rule, defender.Alive) is { } entrant)
                {
                    (extraAttackers ??= new()).Add((entrant, defender));
                }
            }
        }
        if (player.HasCombatKeywords && !Finished)
        {
            int battleCry = 0;
            for (int i = 0; i < attackers.Length && !Finished; i++)
            {
                var attacker = attackers[i];
                battleCry += Keyword(attacker, EffectKind.BattleCry);
                foreach (Effect mobilize in attacker.Card.Effects)
                {
                    if (mobilize.Kind != EffectKind.Mobilize || attacker.Removed || attacker.Land
                        || !attacker.Creature || !attacker.IsActive(mobilize))
                    {
                        continue;
                    }

                    var additions = player.CreatureBatchAdditions();
                    bool batch = player.HasTokenBatchEvents || !additions.Empty;
                    int first = player.Board.Count;
                    for (int j = 0; j < mobilize.Amount && !Finished; j++)
                    {
                        var token = GoldfishEffects.CreateToken(player, 1, attacking: true, inBatch: batch);
                        (extraAttackers ??= new()).Add((token, targets[i]));
                    }

                    if (batch)
                    {
                        player.CreatureTokenBatchEntered(first, player.Board.Count - first, additions);
                    }
                }

                int myriad = Keyword(attacker, EffectKind.Myriad);
                for (int j = 0; j < myriad && !Finished; j++)
                {
                    var additions = player.CreatureBatchAdditions();
                    bool batch = player.HasTokenBatchEvents || !additions.Empty;
                    // Copies with entry listeners must see siblings from the same Myriad trigger.
                    bool simultaneous = attacker.Card.Rules.Any(rule => rule.When == GoldfishRuleEvent.OtherCreatureEnters);
                    int firstCopy = extraAttackers?.Count ?? 0;
                    foreach (GoldfishRival rival in rivals)
                    {
                        if (rival != targets[i] && rival.Alive && !Finished)
                        {
                            var copy = player.CopyAttacking(attacker, deferTokenBatch: batch, deferEntry: simultaneous);
                            (extraAttackers ??= new()).Add((copy, rival));
                        }
                    }

                    if (extraAttackers is null || firstCopy == extraAttackers.Count)
                    {
                        continue;
                    }
                    if (simultaneous)
                    {
                        for (int k = firstCopy; k < extraAttackers.Count && !Finished; k++)
                        {
                            player.ResolveAttackingCopy(extraAttackers[k].Token, batch);
                        }
                    }
                    if (batch)
                    {
                        player.FinishCreatureTokenBatch(additions);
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

        if (!Finished)
        {
            player.Fire(Trigger.TeamAttack);
        }

        Outcome method = Outcome.Combat;
        List<GoldfishPlayer.Permanent>? deaths = player.BatchDeaths ? new() : null;
        bool passive = !HasActiveOpponents;
        int countAttacking = attackers.Length + (extraAttackers?.Count ?? 0);
        for (int i = 0; i < countAttacking && !Finished; i++)
        {
            var (creature, target) = i < attackers.Length ? (attackers[i], targets[i]) : extraAttackers![i - attackers.Length];
            double fail = creature.TemporaryUnblockable ? 0
                : creature.Card.IsEvasive ? PodRules.EvasiveAttackFailure : PodRules.GroundAttackFailure;
            if (creature.Removed)
            {
                continue;
            }

            if (target.Alive && (passive || player.CombatRoll() >= fail))
            {
                bool infect = player.HasCombatKeywords && Keyword(creature, EffectKind.Infect) > 0;
                bool lifelink = player.HasCombatKeywords && Keyword(creature, EffectKind.Lifelink) > 0;
                int toxic = player.HasCombatKeywords ? Keyword(creature, EffectKind.Toxic) : 0;
                int strikes = creature.TemporaryDoubleStrike || player.HasCombatKeywords && Keyword(creature, EffectKind.DoubleStrike) > 0 ? 2 : 1;
                for (int strike = 0; strike < strikes && target.Alive && !creature.Removed && !Finished; strike++)
                {
                    int power = Math.Max(0, GoldfishEffects.Power(player, creature));
                    target.Life -= infect ? 0 : power;
                    if (power > 0)
                    {
                        target.Poison += toxic + (infect ? power : 0);
                        if (target.Poison >= PodRules.LethalPoison)
                        {
                            method = Outcome.Combat;
                        }
                        if (lifelink)
                        {
                            player.GainLife(power);
                        }

                        GoldfishEffects.Apply(player, creature.Card, Trigger.CombatDamage, creature, power,
                            defendingSeat: Array.IndexOf(Rivals, target));
                        if (player.QueueArtifactCombatGrants(creature, power))
                        {
                            player.ResolveTriggers();
                        }
                    }

                    if (player.IsCommander(creature.Id))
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

            if (!passive && player.CombatRoll() < PodRules.AttackerDeath && !creature.TemporaryIndestructible)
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

        if (!Finished)
        {
            CheckOpponents(method);
        }

        if (deaths is { Count: > 0 })
        {
            player.RemoveCreatures(deaths);
        }

        player.EndAttackEntries(null);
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

    /// <summary>Checks whether the full declared attack can defeat the target rival.</summary>
    private static bool FullAttackIsLethal(GoldfishPlayer player, GoldfishPlayer.Permanent[] attackers, GoldfishRival target)
    {
        int life = 0;
        int poison = target.Poison;
        foreach (var attacker in attackers)
        {
            var (lifeDamage, poisonDamage, damage) = DamageEstimate(attacker, Math.Max(0, GoldfishEffects.Power(player, attacker)));
            life += lifeDamage;
            poison += poisonDamage;
            if (life >= target.Life || poison >= PodRules.LethalPoison
                || (player.IsCommander(attacker.Id)
                    && damage + target.CommanderDamage[attacker.Id] >= PodRules.CommanderDamage))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks whether one attacker can finish the rival through life loss or poison.</summary>
    private static bool IsLethal(GoldfishPlayer player, GoldfishPlayer.Permanent attacker, GoldfishRival rival, int power)
    {
        var (life, poison, damage) = DamageEstimate(attacker, Math.Max(0, power));
        return life >= rival.Life || poison + rival.Poison >= PodRules.LethalPoison
            || (player.IsCommander(attacker.Id)
                && damage + rival.CommanderDamage[attacker.Id] >= PodRules.CommanderDamage);
    }

    /// <summary>Estimates an attacker's life damage, poison, and total damage.</summary>
    private static (int Life, int Poison, int Damage) DamageEstimate(GoldfishPlayer.Permanent attacker, int power)
    {
        int strikes = attacker.TemporaryDoubleStrike || Keyword(attacker, EffectKind.DoubleStrike) > 0 ? 2 : 1;
        bool infect = Keyword(attacker, EffectKind.Infect) > 0;
        int damage = power * strikes;
        int poison = power > 0 ? Keyword(attacker, EffectKind.Toxic) * strikes : 0;
        return (infect ? 0 : damage, poison + (infect ? damage : 0), damage);
    }

    /// <summary>Returns a creature's amount for the requested modeled combat keyword.</summary>
    private static int Keyword(GoldfishPlayer.Permanent permanent, EffectKind kind)
    {
        if (permanent.Removed || (!permanent.Creature && (permanent.Land || kind != EffectKind.Exalted)))
        {
            return 0;
        }

        int amount = 0;
        foreach (var effect in permanent.Card.Effects)
        {
            if (effect.Kind == kind && permanent.IsActive(effect))
            {
                amount += effect.Amount;
            }
        }

        return amount;
    }

    /// <summary>Runs the game until the pilot wins, loses, or reaches the turn limit.</summary>
    internal void Play(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _player?.Open();
        for (Turn = 1; Turn <= PodRules.TurnLimit && !Finished; Turn++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int rivalSeat = 0;
            for (int seat = 0; seat <= Rivals.Length && !Finished; seat++)
            {
                if (seat == _playerSeat)
                {
                    _ownTurns++;
                    _chooser?.Situation.StartTurn();
                    _player?.TakeTurn();
                    _chooser?.Situation.EndTurn();
                }
                else
                {
                    _player?.BeginTriggerTurn();
                    RivalTurn(rivalSeat++);
                }

                _player?.Mana.ClearFloating();
                if (seat == _playerSeat && _player is { } player)
                {
                    _wipeProbe?.AfterPlayerTurn(player, Turn, Result);
                }
            }
        }

        Turn--;
        if (StackStopReason is not null)
        {
            return;
        }
        _health?.EndGame(Turn, Result);
        Statistics?.AddGame(Result, Turn, Rivals, LosingOpponent);
        _chooser?.Complete();
    }

    /// <summary>Determines whether an abstract rival can stop the spell currently being cast.</summary>
    bool IGoldfishDriver.AnswerSpell(GoldfishCard spell, bool commander)
    {
        if (!TryRivalCounter(spell, commander) || _player?.Protect(PlayerAnswer.Counterspell) == true)
        {
            return false;
        }
        RecordRivalCounter();
        return true;
    }

    internal bool TryRivalCounter(GoldfishCard spell, bool commander, bool syntheticFrame = false,
        GoldfishTriggerQueue.SoloCombo? combo = null)
    {
        if (!HasActiveOpponents || TableCounterspell.CannotBeCountered(spell) || _player?.SpellsUncounterable() == true)
        {
            return false;
        }

        int step = spell.ManaValue >= 7 ? 3 : spell.ManaValue >= 5 ? 2 : spell.ManaValue >= 3 ? 1 : 0;
        double chance = Math.Min(3, step + (commander ? 1 : 0)) switch
        {
            1 => PodRules.LowSpellCounterChance,
            2 => PodRules.MediumSpellCounterChance,
            3 => PodRules.HighSpellCounterChance,
            _ => 0,
        };
        // An uncounterable opener leaves the one counter opportunity for a later legal target.
        if (combo is not null)
        {
            combo.CounterOffered = true;
        }
        if (!UseAnswer(RivalAnswer.Counterspell, combo is not null ? 1 : chance))
        {
            return false;
        }
        if (syntheticFrame)
        {
            SyntheticCounterAttempts++;
        }
        return true;
    }

    internal void RecordRivalCounter()
    {
        if (Statistics is { } stats)
        {
            stats.Counters++;
        }

        _chooser?.Situation.Countered();
    }

    /// <summary>Checks the rivals' available interaction against the pilot's attempted combo.</summary>
    private RivalAnswer StopCombo(bool permanentPiece)
    {
        RivalAnswer stopped = RivalAnswer.Blank;
        if (_player?.SpellsUncounterable() != true && UseAnswer(RivalAnswer.Counterspell, 1)
            && _player?.Protect(PlayerAnswer.Counterspell) != true)
        {
            stopped = RivalAnswer.Counterspell;
        }
        else if (permanentPiece && UseAnswer(RivalAnswer.Removal, PodRules.ComboRemovalChance)
            && _player?.Protect(PlayerAnswer.Counterspell | PlayerAnswer.TargetedRemoval) != true)
        {
            stopped = RivalAnswer.Removal;
        }

        if (stopped != RivalAnswer.Blank && Statistics is { } stats)
        {
            stats.Stopped++;
            if (stopped == RivalAnswer.Counterspell)
            {
                stats.Counters++;
            }
        }

        if (stopped == RivalAnswer.Counterspell)
        {
            _chooser?.Situation.Countered();
        }

        return stopped;
    }

    internal bool CanSweep => Array.Exists(Rivals, static rival =>
        rival.Alive && rival.Profile is { } profile && rival.Pressure >= profile.PressureGrace);

    /// <summary>Clears creatures and updates the modeled clocks affected by the board wipe.</summary>
    internal void Sweep()
    {
        SweepRivals();
        _player?.SweepCreatures();
    }

    // Variable sweeps resolve their own creature effects. Only the rival clocks are shared.
    internal void SweepRivals()
    {
        foreach (GoldfishRival rival in Rivals)
        {
            rival.Pressure = 0;
            if (rival.Profile?.SweepDelaysWin == true)
            {
                rival.WinTurn++;
            }
        }
    }

    /// <summary>Records a loss if the pilot has no life left and attributes it when an opponent is known.</summary>
    private void CheckLife(PodArchetype? opponent = null)
    {
        if (Life <= 0)
        {
            Result = Outcome.LifeTotal;
            LosingOpponent = opponent;
        }
    }

    /// <summary>Records a win once every abstract rival has been eliminated.</summary>
    private void CheckOpponents(Outcome method)
    {
        foreach (GoldfishRival rival in Rivals)
        {
            if (rival.Alive)
            {
                return;
            }
        }

        Result = method;
    }

    /// <summary>Checks the chance of a rival answer and commits it when the rival can use it.</summary>
    private bool UseAnswer(RivalAnswer answer, double chance)
    {
        if (_player?.SuppressRivalSpells == true)
        {
            return false;
        }
        foreach (GoldfishRival rival in Rivals)
        {
            if (rival.Alive && rival.Use(answer, chance))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Advances one rival's resources, pressure, and modeled winning attempts.</summary>
    internal void RivalTurn(int seat)
    {
        GoldfishRival rival = Rivals[seat];
        if (rival.Profile is not { } profile || !rival.Alive)
        {
            return;
        }

        ResolveRivalTurn(seat, rival, profile);
        // A solo round uses one turn number for the pilot and every rival.
        _player?.ExpireCleanupGrants();
    }

    private void ResolveRivalTurn(int seat, GoldfishRival rival, PodProfile profile)
    {
        rival.TakeTurn();
        if (rival.Alive && _player is { HasOpponentCastEvents: true } playerWithCastEvents)
        {
            // Why: One-deck games model one spell on each living rival's turn because those rivals have no decks.
            playerWithCastEvents.Fire(Trigger.OpponentCastsSpell);
            if (Finished || !rival.Alive)
            {
                return;
            }
        }

        if (Turn >= rival.WinTurn)
        {
            if (!StopRivalWin(seat))
            {
                Result = Outcome.RivalWin;
                LosingOpponent = profile.Archetype;
                return;
            }

            rival.WinTurn += profile.RetryDelay;
        }

        rival.Use(RivalAnswer.Counterspell, PodRules.AnswerUsedElsewhereChance);
        if (_player is { } player)
        {
            FightPlayer(rival, player);
        }
        else
        {
            rival.Use(RivalAnswer.Removal, PodRules.AnswerUsedElsewhereChance);
        }

        ApplyPressure(rival, profile);
    }

    /// <summary>Tests whether the pilot can stop the rival's current winning attempt.</summary>
    private bool StopRivalWin(int seat)
    {
        for (int offset = 1; offset < Rivals.Length; offset++)
        {
            GoldfishRival other = Rivals[(seat + offset) % Rivals.Length];
            if (other.Alive && (other.Use(RivalAnswer.Counterspell, 1)
                || other.Use(RivalAnswer.Removal, PodRules.ComboRemovalChance)))
            {
                return true;
            }
        }

        if (_player is null || !_player.Protect(PlayerAnswer.Counterspell, stopWin: true))
        {
            return false;
        }

        if (Statistics is { } stats)
        {
            stats.RivalWinsStopped++;
        }

        return true;
    }

    /// <summary>Resolves the rival's modeled combat against the pilot and its blockers.</summary>
    private void FightPlayer(GoldfishRival rival, GoldfishPlayer player)
    {
        int creatures = player.CreatureCount;
        double sweepChance = PodRules.SweeperChance * (creatures >= 3 ? PodRules.ThreeCreatureSweeperMultiplier
            : creatures == 2 ? PodRules.TwoCreatureSweeperMultiplier : 1);
        if (Turn >= PodRules.EarliestSweeperTurn && rival.Use(RivalAnswer.Sweeper, sweepChance)
            && !player.Protect(PlayerAnswer.Counterspell | PlayerAnswer.Destroy))
        {
            // Why: a death trigger can tutor during the sweep.
            if (_chooser is not null && player.CreatureCount > 0)
            {
                _chooser.Situation.Wiped();
            }

            player.SweepCreatures();
            if (Statistics is { } stats)
            {
                stats.Sweepers++;
            }
        }

        var target = player.RemovalTarget();
        if (target is null)
        {
            rival.Use(RivalAnswer.Removal, PodRules.AnswerUsedElsewhereChance);
        }
        else if (!rival.Use(RivalAnswer.Removal, PodRules.AnswerUsedElsewhereChance))
        {
            double chance = player.Ahead ? PodRules.AheadRemovalChance
                : creatures <= 1 ? PodRules.LittleRemovalChance : PodRules.NormalRemovalChance;
            if (target.Card.HasBoardProtection)
            {
                chance *= PodRules.BoardProtectionMultiplier;
            }

            if (rival.Use(RivalAnswer.Removal, chance))
            {
                if (!player.Protect(PlayerAnswer.Counterspell | PlayerAnswer.TargetedRemoval))
                {
                    _chooser?.Situation.Removed();
                    player.Remove(target);
                }
            }
        }
    }

    /// <summary>Applies an abstract rival's pressure to the pilot and checks for loss.</summary>
    private void ApplyPressure(GoldfishRival rival, PodProfile profile)
    {
        if (rival.Pressure <= profile.PressureGrace)
        {
            return;
        }

        Span<int> targets = stackalloc int[PodRules.Rivals];
        int count = 0;
        // A passive player has a seat but does not end the clock when eliminated.
        if (Life > 0)
        {
            targets[count++] = -1;
        }

        for (int i = 0; i < Rivals.Length; i++)
        {
            if (Rivals[i].Alive && Rivals[i] != rival)
            {
                targets[count++] = i;
            }
        }

        if (count == 0)
        {
            return;
        }

        int target = targets[(int)(rival.Roll() * count)];
        double damage = rival.Roll() * profile.PressureGrowth * (rival.Pressure - profile.PressureGrace);
        if (target >= 0)
        {
            Rivals[target].Life -= damage;
            return;
        }

        Life -= damage * (_player?.Ahead == true ? PodRules.AheadPressureMultiplier : 1)
            * (_player?.CreatureCount >= 3 ? PodRules.WideBoardPressureMultiplier : 1);
        if (_player is not null)
        {
            CheckLife(profile.Archetype);
        }
    }
}
