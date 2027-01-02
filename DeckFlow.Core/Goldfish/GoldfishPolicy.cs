using System.Numerics;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Chooses the pilot's spells, mana uses, and other modeled actions.</summary>
internal sealed partial class GoldfishPolicy
{
    private readonly GoldfishPlayer _player;
    private readonly GoldfishCombos _combos;
    private readonly bool _hasComboAttempts;
    private readonly GoldfishChooser? _chooser;
    private bool _held;
    private int _decisionNumber;
    internal const int ActivationLimit = 5;

    // Leave the final quarter of a standard turn's trigger budget for combat, responses
    // and cleanup. The stack still checks every trigger, including mandatory chains.
    internal bool PassOnOptionalActions => Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } pilot }
        && pilot.TriggerLimit - pilot.RemainingTriggers >= GoldfishTriggerQueue.Limit * 3 / 4;
    private Dictionary<GoldfishPlayer.Permanent, int>? _activationCounts;
    private IGoldfishDriver Driver => _player.Driver;

    /// <summary>Initializes the pilot policy with its known combos and optional decision chooser.</summary>
    internal GoldfishPolicy(GoldfishPlayer player, IReadOnlyList<GoldfishCombos.Attempt> attempts, bool breakTiesBySlot,
        GoldfishChooser? chooser = null)
    {
        _player = player;
        _chooser = chooser;
        BreakTiesBySlot = breakTiesBySlot;
        _combos = new GoldfishCombos(player, attempts);
        _hasComboAttempts = attempts.Count > 0;
        Search = new GoldfishSearch(player, this, _combos);
    }

    internal GoldfishSearch Search { get; }

    internal bool BreakTiesBySlot { get; }

    internal bool HasNearCombo => _combos.HasNearCombo();

    /// <summary>Checks whether a card slot is part of one of the pilot's modeled combo attempts.</summary>
    internal bool IsPiece(int id) => id >= 0 && _combos.IsPiece(_player.Card(id).Name);

    internal GoldfishSituation? Situation => _chooser?.Situation;

    /// <summary>Clears the pilot's decision to hold spells at the start of its turn.</summary>
    internal void StartTurn()
    {
        _held = false;
        _activationCounts?.Clear();
    }

    /// <summary>Asks the optional chooser to select from the legal options or keeps the policy default.</summary>
    internal int Choose(GoldfishDecisionKind kind, GoldfishCastingPass pass, int defaultId, IReadOnlyList<GoldfishOption> options,
        GoldfishOpeningHand openingHand = default)
    {
        if (_chooser is null || options.Count < 2)
        {
            return defaultId;
        }

        var decision = new GoldfishDecision(++_decisionNumber, kind, Driver.Turn, pass, defaultId, options,
            _chooser.Situation.Current(Driver.ShouldHoldAnswers), openingHand);
        int chosen = _chooser.Choose(decision);
        return options.Any(option => option.Id == chosen)
            ? chosen
            : throw new InvalidOperationException("The chooser selected an illegal option.");
    }

    /// <summary>Evaluates whether the opening hand has enough lands and early mana to keep.</summary>
    internal bool KeepOpeningHand(int bottoms)
    {
        int lands = 0;
        int cheapMana = 0;
        int cheapManaWithoutLandFaces = 0;
        bool earlySpell = false;
        foreach (int id in _player.Hand)
        {
            GoldfishCard card = _player.Card(id);
            if (card.HasLandFace)
            {
                lands++;
            }
            if (card.ManaValue <= 2 && IsMana(card))
            {
                cheapMana++;
                cheapManaWithoutLandFaces += card.HasLandFace ? 0 : 1;
            }

            earlySpell |= !card.IsLand && card.CastingCost.IsPayable && card.ManaValue <= 3;
        }

        int halfLands = 2 * lands + cheapManaWithoutLandFaces;
        bool keep = halfLands is >= 4 and <= 10 && earlySpell;
        return _chooser is null ? keep : Choose(GoldfishDecisionKind.OpeningHand, GoldfishCastingPass.None,
            keep ? GoldfishOption.KeepId : 1, [new(GoldfishOption.KeepId, "keep"), new(1, "mulligan")],
            new(lands, cheapMana, PodRules.HandSize - bottoms)) == GoldfishOption.KeepId;
    }

    /// <summary>Selects and removes the least useful card given the current lands and combo pieces.</summary>
    internal int Discard()
    {
        int lands = 0;
        foreach (int id in _player.Hand)
        {
            if (_player.Card(id).HasLandFace)
            {
                lands++;
            }
        }

        int worst = -1;
        int worstScore = int.MaxValue;
        foreach (int id in _player.Hand)
        {
            GoldfishCard card = _player.Card(id);
            int score = card.HasLandFace ? (lands <= 3 ? 80 : 5)
                : IsPiece(id) ? 100 : card.IsModelled ? 40 - (int)card.ManaValue : 0;
            if (score < worstScore || (score == worstScore && Compare(id, worst) > 0))
            {
                worst = id;
                worstScore = score;
            }
        }

        _player.Hand.Remove(worst);
        return worst;
    }

    /// <summary>Chooses a land play from an available origin and puts it onto the battlefield.</summary>
    internal bool PlayLand(bool temporaryOnly = false)
    {
        int milled = _player.ChooseMilledLand();
        bool played = temporaryOnly && milled < 0 ? _player.PlayExiledLand() : TryPlayLand(milled);
        if (played)
        {
            // A land play is complete before the next land or spell decision. Lands put onto the
            // battlefield by an effect wait for the enclosing action to finish instead.
            (Driver as TableGame.Seat)?.Game.StackPilot?.FinishModelAction();
        }
        return played;
    }

    private bool TryPlayLand(int milled)
    {
        ManaColor colors = LandColors();
        int best = ChooseLandFromHand(colors, actualLandOnly: false);
        int top = _player.TopCard;
        bool landsFromTop = top >= 0 && _player.CanPlayLandFromTop();
        GoldfishPlayer.Permanent? historicPermission = landsFromTop ? null : _player.HistoricTopSource(top);
        if (landsFromTop || historicPermission is not null)
        {
            _player.RecordSlotAccess(top);
            var topCard = _player.Card(top);
            if (topCard.IsLand && (best < 0 || (_player.Card(best).ExpectedLandMana.Colors & ~(colors | topCard.ExpectedLandMana.Colors)) == 0))
            {
                _player.PlayLandFromTop(top, historicPermission);
                return true;
            }
        }

        return _player.PlayExiledLand()
            || (milled >= 0 && (best < 0 || _player.Card(milled).IsLand) && _player.PlayMilledLand(milled))
            || EnterLandFromHand(best, tapped: false);
    }

    /// <summary>Chooses a land card to put onto the battlefield without spending a land play.</summary>
    internal bool PutLandFromHand(bool tapped) =>
        EnterLandFromHand(ChooseLandFromHand(LandColors(), actualLandOnly: true), tapped);

    /// <summary>Ranks eligible lands by the colors and resources the pilot still needs.</summary>
    private int ChooseLandFromHand(ManaColor colors, bool actualLandOnly)
    {
        int best = -1;
        int score = -1;
        Mana previous = default;
        bool enables = false;
        foreach (int id in _player.Hand)
        {
            GoldfishCard card = _player.Card(id);
            if (!card.HasLandFace || (actualLandOnly && !card.IsLand))
            {
                continue;
            }

            if (card.EntersUntapped && card.ExpectedLandMana != previous)
            {
                previous = card.ExpectedLandMana;
                enables = EnablesSpell(previous);
            }

            int value = (card.IsLand ? 100 : 0)
                + (card.EntersUntapped && enables ? 40 : 0)
                + 2 * BitOperations.PopCount((uint)(card.ExpectedLandMana.Colors & ~colors))
                + (card.EntersUntapped ? 1 : 0);
            if (value > score || (value == score && Compare(id, best) < 0))
            {
                best = id;
                score = value;
            }
        }

        return best;
    }

    /// <summary>Removes the selected land from hand and applies its entry tap state.</summary>
    private bool EnterLandFromHand(int best, bool tapped)
    {
        if (best >= 0)
        {
            _player.Hand.Remove(best);
            _player.EnterLand(best, tapped);
        }

        return best >= 0;
    }

    /// <summary>Checks whether the pilot can advance or complete a modeled combo now.</summary>
    internal void CheckCombo() => _combos.TryWin();

    /// <summary>Checks for a modeled finish using pieces already on the battlefield.</summary>
    internal void CheckBoardCombo() => _combos.TryWin(boardOnly: true);

    /// <summary>Chooses and attempts the next spell, ritual, or discard-mana action.</summary>
    internal GoldfishCastResult CastNext(bool exileOnly = false, bool convokeOnly = false)
    {
        if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } modelStack })
        {
            modelStack.FinishModelAction();
            if (Driver.Finished)
            {
                return GoldfishCastResult.None;
            }
        }
        bool requiresProgress = Driver.RequiresCastProgress;
        int cardsTaken = _player.CardsTakenFromOrigin;
        int discardManaActivations = _player.DiscardManaActivations;
        if (!exileOnly && !convokeOnly && Driver.CanAttemptCombos && (requiresProgress || _hasComboAttempts))
        {
            int availableBeforeCombo = requiresProgress ? 0 : _player.Mana.Available;
            if (_combos.TryWin())
            {
                GoldfishCastResult result = _player.DiscardManaActivations != discardManaActivations
                    ? GoldfishCastResult.Progress
                    : ProgressAfterPayment(availableBeforeCombo);
                if (result == GoldfishCastResult.Progress || Driver.Finished)
                {
                    return result;
                }
            }
        }

        if (PassOnOptionalActions || (_held && !exileOnly))
        {
            return GoldfishCastResult.Hold;
        }

        List<CastOption>? options = _chooser is not null && !exileOnly && !convokeOnly ? [] : null;
        int available = _player.Mana.Available;
        Cost? reserve = Reserve(available);
        int best = FindSpell(available, reserve, useRituals: false, out var castPlan, exileOnly, convokeOnly, options);
        if (best < 0 && !_held && HasRitualInHand())
        {
            best = FindSpell(available, reserve, useRituals: true, out castPlan, exileOnly, convokeOnly, options);
        }

        if (best < 0 && _chooser is null && !exileOnly && !convokeOnly && _player.HasDiscardMana
            && TryActivateDiscardManaForSpell(reserve))
        {
            return GoldfishCastResult.Progress;
        }

        if (options is { Count: > 0 })
        {
            var choices = new List<GoldfishOption>(options.Count + 1);
            foreach (CastOption candidate in options)
            {
                choices.Add(candidate.Option);
            }

            choices.Add(new GoldfishOption(GoldfishOption.HoldId, "hold", available));
            best = Choose(GoldfishDecisionKind.Cast, _player.AfterCombat ? GoldfishCastingPass.AfterCombat : GoldfishCastingPass.Main,
                best, choices);
            if (best < 0)
            {
                _held = true;
                return GoldfishCastResult.Hold;
            }

            foreach (CastOption candidate in options)
            {
                if (candidate.Option.Id == best)
                {
                    castPlan = candidate.Plan;
                    break;
                }
            }
        }

        GoldfishPlayer.Permanent? historicPermission = _player.HistoricTopSource(best);
        var graveyard = _player.MilledPermission(best) ?? _player.FlashbackPermission(best);
        Cost? flashback = graveyard is { Flashback: true } ? _player.Card(best).FlashbackCost : null;
        if (castPlan.Rituals is { } rituals)
        {
            if (!_player.Mana.CastRituals(rituals, reserve: Driver.KeepsReserveUntapped ? SpellReserve(best, reserve) : null)
                || Driver.Finished)
            {
                return ProgressAfterPayment(available);
            }

            if (CanExchangeHand(best, _player.Card(best)) == false
                || !_player.Mana.Pay(_player.CostToPay(best, out int ritualTax, out _, alternativeCost: flashback),
                    ritualTax, spend: false, reserve: SpellReserve(best, reserve),
                    effectLife: LifeLoss(_player, best)))
            {
                return CastProgress(_player.CardsTakenFromOrigin != cardsTaken);
            }
        }

        if (best < 0 || (historicPermission is not null && _player.HistoricTopSource(best) != historicPermission)
            || (graveyard is not null && !_player.MayUseGraveyardPermission(best, graveyard)))
        {
            return CastProgress(_player.CardsTakenFromOrigin != cardsTaken);
        }

        GoldfishCard spell = _player.Card(best);
        TableRemoval.Target target = default;
        Cost? castReserve = Driver.KeepsReserveUntapped ? ReserveForCast(best, spell, reserve) : null;
        int counterX = Driver is TableGame.Seat && TableGame.IsCounterDamageSource(spell)
            ? _player.PlaysFreeFromExile(best) ? 0 : LargestCounterDamageX(best, castReserve)
            : 1;
        Cost cost = _player.CostToPay(best, out int tax, out _, counterX: counterX, alternativeCost: flashback);
        if (PlanOverload(best, spell, castReserve) is { } alternate)
        {
            (target, cost, tax) = alternate;
        }
        else if (!Driver.ChooseInteraction(spell, ref target))
        {
            return CastProgress(_player.CardsTakenFromOrigin != cardsTaken);
        }

        if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: false } pilot } seat)
        {
            if (!spell.IsPermanent || historicPermission is not null || target != default || spell.HasConvoke)
            {
                throw new NotSupportedException("The pilot policy supports permanent spells from hand only.");
            }
            pilot.Cast(seat, best, cost, tax, castReserve);
            // A paid spell that was countered still advanced the turn.
            return CastProgress(_player.CardsTakenFromOrigin != cardsTaken);
        }

        int? sweepX = null;
        int effectLife = LifeLoss(_player, best) + target.DeathLoss();
        if (spell.VariableSweep is not null)
        {
            var choice = PlanSweep(best, SweepPayment.Direct, cost, tax, castReserve);
            if (choice.X == 0)
            {
                return CastProgress(_player.CardsTakenFromOrigin != cardsTaken);
            }
            sweepX = choice.X;
            effectLife = choice.Life;
        }

        // Keep the selected payoff payable this turn. Unlike a held answer it can use floating mana.
        bool persistentReserve = castReserve is not null || castPlan.FollowUp is null;
        castReserve ??= castPlan.FollowUp;
        if (graveyard is { Flashback: true })
        {
            graveyard = graveyard with { Reserve = castReserve, PersistentReserve = persistentReserve };
        }

        if (!_player.TrySelectSpellTarget(spell, out var modeTarget)
            || !_player.PayCastCost(best, ref spell, modeTarget, cost, tax, spend: flashback is null, effectLife: effectLife,
                reserve: castReserve, convoke: spell.HasConvoke, persistentReserve: persistentReserve))
        {
            return CastProgress(_player.CardsTakenFromOrigin != cardsTaken);
        }

        _player.Cast(best, target: target, paidSweep: spell.TableInteraction.Kind == TableRemoval.Kind.Sweep,
            historicPermission: historicPermission, counterX: counterX, graveyardCost: graveyard, modeTarget: modeTarget,
            selectedX: sweepX, searchReserve: spell.VariableSearch is null ? null : castReserve,
            offspringPaid: spell.OffspringPaid);
        return ProgressAfterPayment(available);

        // Each payment-only retry consumes a creature or life the refused spell or its payment needs,
        // so retries end even if a trigger adds mana in between.
        GoldfishCastResult ProgressAfterPayment(int manaBefore) => CastProgress(_player.CardsTakenFromOrigin != cardsTaken
            || (!requiresProgress && _player.Mana.Available < manaBefore));
    }

    /// <summary>Finds a suitable spell whose payment can be enabled by discard mana.</summary>
    private bool TryActivateDiscardManaForSpell(Cost? reserve)
    {
        int best = -1;
        int bestScore = 0;
        SweepPlan selectedSweep = default;
        int selectedDeathLoss = 0;
        var commanders = Enumerable.Range(0, _player.CommanderCount).Where(id => !_player.CommanderInPlay[id]);
        foreach (int id in commanders.Concat(_player.Hand))
        {
            GoldfishCard card = _player.Card(id);
            TableRemoval.Target target = default;
            if (!CanConsider(id, card) || !Driver.ChooseInteraction(card, ref target))
            {
                continue;
            }

            Cost cost = _player.CostToPay(id, out int tax);
            if (!IncludeSearchMinimum(id, card, ref cost))
            {
                continue;
            }
            int score = Score(id, card);
            if (score <= 0 || score < bestScore || (score == bestScore && Compare(id, best) >= 0))
            {
                continue;
            }

            Cost? keep = ReserveForCast(id, card, reserve);
            SweepPlan choice = default;
            if (card.VariableSweep is not null)
            {
                choice = PlanSweep(id, SweepPayment.Discard, cost, tax, keep);
            }
            int deathLoss = target.DeathLoss();
            if (card.VariableSweep is null
                ? _player.Mana.CanPayAfterDiscardMana(cost, tax, keep, id, effectLife: LifeLoss(_player, id) + deathLoss)
                : choice.X > 0)
            {
                selectedSweep = choice;
                selectedDeathLoss = deathLoss;
                best = id;
                bestScore = score;
            }
        }

        if (best < 0)
        {
            return false;
        }

        var spell = _player.Card(best);
        var targetCost = _player.CostToPay(best, out int targetTax);
        return IncludeSearchMinimum(best, spell, ref targetCost)
            && _player.Mana.TryActivateDiscardManaFor(targetCost, targetTax, ReserveForCast(best, spell, reserve), best,
                effectLife: selectedSweep.X > 0 ? selectedSweep.Life : LifeLoss(_player, best) + selectedDeathLoss, reserveCards: selectedSweep.Cards);
    }

    /// <summary>Finds the largest payable X while preserving the selected reserve.</summary>
    private int LargestCounterDamageX(int id, Cost? reserve)
    {
        int low = 1;
        int high = Math.Max(1, _player.Mana.Available);
        while (low < high)
        {
            int candidate = low + ((high - low + 1) / 2);
            Cost cost = _player.CostToPay(id, out int tax, out _, candidate);
            if (_player.Mana.Pay(cost, tax, spend: false, reserve: reserve))
            {
                low = candidate;
            }
            else
            {
                high = candidate - 1;
            }
        }

        return low;
    }

    /// <summary>Converts whether an action advanced play into the corresponding cast result.</summary>
    private static GoldfishCastResult CastProgress(bool progressed) =>
        progressed ? GoldfishCastResult.Progress : GoldfishCastResult.None;

    /// <summary>Checks for a usable ritual candidate before running the ritual planner.</summary>
    private bool HasRitualInHand()
    {
        foreach (int id in _player.Hand)
        {
            if (_player.RitualForecast(_player.Card(id)).Amount > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Pairs a legal spell choice with any ritual sequence needed to pay for it.</summary>
    private readonly record struct CastPlan(List<int>? Rituals, Cost? FollowUp);

    private readonly record struct CastOption(GoldfishOption Option, CastPlan Plan);

    /// <summary>Searches eligible casting origins for the best affordable spell or chooser options.</summary>
    private int FindSpell(int available, Cost? reserve, bool useRituals, out CastPlan castPlan, bool exileOnly, bool convokeOnly,
        List<CastOption>? options)
    {
        int best = -1;
        int bestScore = 0;
        castPlan = default;
        if (!exileOnly)
        {
            for (int id = 0; id < _player.CommanderCount; id++)
            {
                if (!_player.CommanderInPlay[id])
                {
                    Consider(id, available, reserve, useRituals, ref best, ref bestScore, ref castPlan, convokeOnly, options);
                }
            }

            foreach (int id in _player.Hand)
            {
                Consider(id, available, reserve, useRituals, ref best, ref bestScore, ref castPlan, convokeOnly, options);
            }

            foreach (int id in _player.WarpedExile)
            {
                Consider(id, available, reserve, useRituals, ref best, ref bestScore, ref castPlan, convokeOnly, options);
            }

            int top = _player.TopCard;
            if (_player.HistoricTopSource(top) is not null)
            {
                Consider(top, available, reserve, useRituals, ref best, ref bestScore, ref castPlan, convokeOnly, options);
            }
        }

        if (!exileOnly)
        {
            if (_player.CanOfferFlashback)
            {
                foreach (int id in _player.Graveyard)
                {
                    if (_player.FlashbackPermission(id) is not null)
                    {
                        Consider(id, available, reserve, useRituals, ref best, ref bestScore, ref castPlan, convokeOnly, options);
                    }
                }
            }
            var milled = _player.MilledCards;
            for (int i = 0; i < milled.Count; i++)
            {
                if (_player.CanPlayMilled(milled[i]))
                {
                    Consider(milled[i].CardId, available, reserve, useRituals, ref best, ref bestScore, ref castPlan, convokeOnly, options);
                }
            }
        }

        IReadOnlyList<int> exiled = _player.PlayableExile;
        for (int i = 0; i < exiled.Count; i++)
        {
            Consider(exiled[i], available, reserve, useRituals, ref best, ref bestScore, ref castPlan, convokeOnly, options);
        }

        return best;
    }

    /// <summary>Breaks ties consistently using the configured deck-slot or card-name ordering.</summary>
    internal int Compare(int left, int right)
    {
        if (BreakTiesBySlot || left == right)
        {
            return left.CompareTo(right);
        }

        string leftName = left < 0 ? "Creature token" : _player.Card(left).Name;
        string rightName = right < 0 ? "Creature token" : _player.Card(right).Name;
        int names = StringComparer.OrdinalIgnoreCase.Compare(leftName, rightName);
        return names != 0 ? names : left.CompareTo(right);
    }

    /// <summary>Checks one spell's legality, priority, and payment before accepting it as a casting candidate.</summary>
    private void Consider(int id, int available, Cost? reserve, bool useRituals,
        ref int best, ref int bestScore, ref CastPlan castPlan, bool convokeOnly, List<CastOption>? options)
    {
        GoldfishCard card = _player.Card(id);
        reserve = ReserveForCast(id, card, reserve);
        var overload = !useRituals ? PlanOverload(id, card, reserve) : null;
        Cost? alternateCost = card.FlashbackCost is not null && _player.FlashbackPermission(id) is not null
            ? card.FlashbackCost : null;
        Cost cost = _player.CostToPay(id, out int tax, out bool discounted, alternativeCost: alternateCost);
        discounted |= alternateCost is not null;
        if (overload is { } alternate)
        {
            cost = alternate.Cost;
            tax = alternate.Tax;
            discounted = true;
        }

        double manaNeeded = GoldfishPlayer.ManaNeeded(card, cost, tax, discounted);
        if (!discounted)
        {
            manaNeeded -= cost.Life / 2.0;
        }

        if (!CanConsider(id, card) || (convokeOnly && !card.HasConvoke)
            || (!card.HasConvoke && !useRituals && manaNeeded > available && !_player.HasLifePayments))
        {
            return;
        }

        if (!IncludeSearchMinimum(id, card, ref cost))
        {
            return;
        }
        int score = overload.HasValue ? 800 : Score(id, card);
        if (score <= 0)
        {
            return;
        }

        Cost? payoff = null;
        if (!useRituals && reserve is null && _player.PendingSpellCopies == 0
            && card.Rules is [{ Actions: [{ Action: GoldfishOperation.CopyNextSpell }] }])
        {
            score = ScoreCopySetup(id, score, cost, tax, out payoff);
        }

        bool improves = score > bestScore || (score == bestScore && Compare(id, best) < 0);
        if (options is null && !improves)
        {
            return;
        }

        Span<int> manaLeft = stackalloc int[1];
        if (!TrySpellPayment(id, card, cost, tax, reserve, useRituals, out var plan, options is null ? default : manaLeft))
        {
            return;
        }

        var payment = new CastPlan(plan, payoff);
        options?.Add(new CastOption(new GoldfishOption(id, card.Name, manaLeft[0]), payment));
        if (!improves)
        {
            return;
        }

        castPlan = payment;
        best = id;
        bestScore = score;
    }

    // Prefer the setup just before a simple payoff that both spells can afford. Keep its
    // ordinary score otherwise, since the cast itself can enable storm or other triggers.
    private int ScoreCopySetup(int id, int score, Cost cost, int tax, out Cost? payoff)
    {
        payoff = null;
        foreach (int next in _player.Hand)
        {
            var spell = _player.Card(next);
            if (next == id || !spell.IsInstantOrSorcerySpell || spell.CastingCost.HasX
                || spell.Effects is not [{ Trigger: Trigger.Resolution, Amount: > 0 } effect]
                || effect.Kind is not (EffectKind.LifeGain or EffectKind.Draw or EffectKind.Tokens
                    or EffectKind.OpponentLifeLoss or EffectKind.Treasure)
                || !IsCastable(_player, spell) || !CanConsider(next, spell) || !_player.MayCast(next)
                || !_player.MayCastSequence([id, next])
                || (effect.Kind == EffectKind.Draw && !_player.CanPayForLifeDraw(2 * effect.Amount, 0)))
            {
                continue;
            }

            Cost followUp = _player.CostToPay(next, out int extra);
            if (extra > 0)
            {
                followUp = followUp with { Generic = followUp.Generic + extra };
            }
            int priority = Score(next, spell) + 1;
            if (priority > score && _player.Mana.Pay(cost, tax, spend: false, reserve: followUp, persistentReserve: false))
            {
                score = priority;
                payoff = followUp;
            }
        }
        return score;
    }

    /// <summary>Tests direct payment or finds a ritual plan while preserving the chosen reserve.</summary>
    private bool TrySpellPayment(int id, GoldfishCard card, Cost cost, int tax, Cost? reserve, bool useRituals,
        out List<int>? rituals, Span<int> manaLeft = default)
    {
        if (card.VariableSweep is not null)
        {
            var choice = PlanSweep(id, useRituals ? SweepPayment.Ritual : SweepPayment.Direct, cost, tax, reserve, manaLeft);
            rituals = choice.Rituals;
            return choice.X > 0;
        }

        int lifeLoss = LifeLoss(_player, id);
        if (card.TableInteraction.Kind == TableRemoval.Kind.Targeted && Driver is TableGame.Seat seat)
        {
            lifeLoss += seat.FindRemoval(card).DeathLoss();
        }
        _player.TrySelectSpellTarget(card, out var modeTarget);
        rituals = useRituals ? _player.Mana.PlanRituals(cost, tax, reserve, excluded: id, effectLife: lifeLoss, manaLeft: manaLeft) : null;
        return useRituals ? rituals is not null : _player.Mana.PayForSpell(card, modeTarget, cost, tax, spend: false, reserve: reserve, effectLife: lifeLoss,
            convoke: card.HasConvoke, manaLeft: manaLeft);
    }

    /// <summary>Finds a legal overload target and tests the alternative casting cost.</summary>
    private (TableRemoval.Target Target, Cost Cost, int Tax)? PlanOverload(int id, GoldfishCard card, Cost? reserve)
    {
        if (_player.PlaysFreeFromExile(id) || card.TableInteraction.OverloadCost is not { } overload
            || Driver.FindOverload(card) is not { Caster: not null } target)
        {
            return null;
        }

        Cost cost = _player.CostToPay(id, out int tax, out _, alternativeCost: overload);
        return _player.Mana.Pay(cost, tax, spend: false, reserve: reserve, effectLife: LifeLoss(_player, id))
            ? (target, cost, tax) : null;
    }

    /// <summary>Keeps the appropriate answer reserve without reserving this spell against its own overload payment.</summary>
    private Cost? ReserveForCast(int id, GoldfishCard card, Cost? reserve) =>
        card.TableInteraction.OverloadCost is not null && Driver.KeepsReserveUntapped
            ? TableReserve(excluded: id)
            : SpellReserve(id, reserve);

    /// <summary>Releases an untapped reserve for the first commander cast and otherwise retains it.</summary>
    private Cost? SpellReserve(int id, Cost? reserve) =>
        Driver.KeepsReserveUntapped && _player.IsFirstCommanderCast(id) ? null : reserve;

    /// <summary>Checks whether the pilot would use a free cast opportunity for the card.</summary>
    internal bool WantsFreeCast(int id, GoldfishCard card, out int? selectedX)
    {
        selectedX = null;
        if (!IsModelledForDriver(card) || !CanConsider(id, card))
        {
            return false;
        }
        if (card.VariableSearch is { } search)
        {
            return MinimumSearchX(search) == 0;
        }
        if (card.VariableSweep is null)
        {
            return Score(id, card) > 0;
        }

        // Casting without the mana cost still requires the declared discard or life payment.
        selectedX = PlanSweep(id, SweepPayment.Score, card.CastingCost).X;
        return selectedX > 0;
    }

    /// <summary>Checks whether the card has a role or interaction recognized by this driver.</summary>
    private bool IsModelledForDriver(GoldfishCard card) =>
        card.IsModelled || Driver.SupportsInteraction(card);

    /// <summary>Checks whether the card is eligible for normal spell selection.</summary>
    private bool CanConsider(int id, GoldfishCard card) =>
        !card.IsLand && Driver.Life > LifeLoss(_player, id) && !card.IsRitual
        && !_player.CannotCastSpells && Driver.CanPlay(card) && _player.TrySelectSpellTarget(card, out _)
        && (card.SpellResponse is null || _player.TrySelectPlayerTarget(card, id, out _))
        && (Driver is not TableGame.Seat { Game.StackPilot.UseCardModels: true } || !_player.WouldOverdrawOnLegendaryCast(card))
        && !card.CombatResponse
        && (!IsPiece(id) || card.IsPermanent || card.SpellMode?.AllowComboPiece == true);

    /// <summary>Totals modeled life losses that apply as the selected card resolves.</summary>
    internal static int LifeLoss(GoldfishPlayer player, int id)
    {
        GoldfishCard card = player.Card(id);
        if (!card.IsPermanent)
        {
            return SpellResolutionLoss(card);
        }
        int loss = 0;

        if (!card.HasApproximateEffects)
        {
            return 0;
        }

        bool isCommander = player.IsCommander(id);
        int? entryCharge = null;
        foreach (Effect effect in card.Effects)
        {
            if (player.FiresOnEntry(card, effect, ref entryCharge, isCommander))
            {
                loss += LifeLoss(effect);
            }
        }

        return loss;
    }

    internal static int SpellResolutionLoss(GoldfishCard card)
    {
        int loss = 0;
        foreach (Effect effect in card.Effects)
        {
            if (effect.Trigger == Trigger.Resolution
                || (effect.Trigger == Trigger.EntersOrAttacks && effect.Kind == EffectKind.LifeLoss && effect.Approximation is not null))
            {
                loss += LifeLoss(effect);
            }
        }
        return loss;
    }

    /// <summary>Returns the known life loss for one effect.</summary>
    private static int LifeLoss(Effect effect) =>
        effect.Kind != EffectKind.LifeLoss ? effect.DrawLifeLoss
            : effect.Approximation is { } approximation ? approximation.MaximumLifeLoss
            : effect.Amount;

    /// <summary>Chooses and pays for an eligible Warp deployment.</summary>
    internal GoldfishPlayer.Permanent? Warp()
    {
        if (!GoldfishStation.CanAddCharge(_player)
            && !(_player.Board.Any(permanent => permanent.Creature)
                && _player.Board.Any(permanent => permanent.Card.Effects.Any(effect =>
                    effect.Kind == EffectKind.TeamPump && effect.Trigger == Trigger.CombatStart
                    && !effect.UntilEndOfTurn && permanent.IsActive(effect)))))
        {
            return null;
        }

        Cost? reserve = Driver.KeepsReserveUntapped ? TableReserve() : Reserve(_player.Mana.Available);
        foreach (int id in _player.Hand)
        {
            GoldfishCard card = _player.Card(id);
            if (card.WarpCost is { } cost && CanConsider(id, card) && _player.MayCast(id)
                && _player.Mana.Pay(cost, reserve: reserve, effectLife: LifeLoss(_player, id)))
            {
                return _player.Cast(id) ? _player.Board.Find(permanent => permanent.Id == id) : null;
            }
        }

        return null;
    }

    /// <summary>Chooses supported permanent abilities and pays their modeled activation costs.</summary>
    internal void Activate()
    {
        if (PassOnOptionalActions)
        {
            return;
        }
        var stack = (Driver as TableGame.Seat)?.Game.StackPilot;
        _player.ActivateCardModels();
        stack?.FinishModelAction();
        if (!_player.HasActivations)
        {
            return;
        }

        Cost? reserve = Reserve(_player.Mana.Available);
        // Attach counter equipment before deciding which counters can safely pay another activation.
        var activators = _player.Board.ToArray();
        static bool CounterEquipment(GoldfishPlayer.Permanent p) =>
            (p.Card.Types & CardType.Equipment) != 0 && p.Card.Effects.Any(e => e.Kind == EffectKind.EquipPlaneswalker);
        if (Array.Exists(activators, CounterEquipment))
        {
            activators = activators.OrderByDescending(CounterEquipment).ToArray();
        }
        foreach (var permanent in activators)
        {
            // A returned priority window resumes the same turn and the same battlefield objects.
            int used = _activationCounts?.GetValueOrDefault(permanent) ?? 0;
            var abilities = permanent.Card.Effects;
            foreach (Effect effect in abilities)
            {
                if (effect.ActivationCost is not { } cost)
                {
                    continue;
                }

                if (effect.Kind == EffectKind.EquipPlaneswalker)
                {
                    // The ordinary equip action chooses one legal mode and its corresponding cost.
                    continue;
                }
                if (effect.Kind == EffectKind.Equip)
                {
                    if (used == 0 && !Driver.Finished && !PassOnOptionalActions && _player.TryEquip(permanent, cost, reserve))
                    {
                        used++;
                    }
                    continue;
                }

                while (used < ActivationLimit && !Driver.Finished && !PassOnOptionalActions && !permanent.Removed
                    && ReferenceEquals(abilities, permanent.Card.Effects) && permanent.IsActive(effect)
                    && permanent.ForeshadowCounters >= effect.ActivationForeshadowCost
                    && (!effect.ActivationTaps || (!permanent.Tapped && _player.Ready(permanent)
                        && (effect.WinsByDrawing(_player.Library.Length) || _player.TapIsFree(permanent) || !WouldAttackForLethal(permanent)))))
                {
                    if (effect.Kind == EffectKind.DoubleCreatureCounters
                        && !_player.Board.Exists(creature => creature.Creature && !creature.Removed && creature.PowerCounters > 0))
                    {
                        break;
                    }

                    if (effect.Kind == EffectKind.TargetCharge && GoldfishStation.ChooseChargeTarget(_player) is null)
                    {
                        break;
                    }

                    if (effect.PrintedActivation is { } choice && (_player.Hand.Count > choice.MaxHand
                        || (effect.Kind == EffectKind.Draw && !effect.WinIfLibraryEmpty && _player.Library.Length < effect.Amount)))
                    {
                        break;
                    }

                    if ((effect.Kind == EffectKind.ReorderLibrary
                        && (permanent.LastLibraryOrderTurn == Driver.Turn || _player.TopCard < 0))
                        || (effect.Kind == EffectKind.DrawThenTop && (_player.TopCard < 0 || !IsPiece(_player.TopCard))))
                    {
                        break;
                    }

                    if (effect.Kind == EffectKind.ShuffleExile && _player.TopCard < 0)
                    {
                        break;
                    }

                    if (effect.Kind == EffectKind.Proliferate && !_player.WouldProliferateChangeAnything())
                    {
                        break;
                    }

                    if (effect.Kind == EffectKind.GraveyardToHand)
                    {
                        if (!_player.TryActivateRecovery(permanent, effect))
                        {
                            break;
                        }
                        used++;
                        continue;
                    }

                    if (effect.Kind == EffectKind.SacrificeFoodForDraw)
                    {
                        if (!_player.TryPayFoodForDraw(effect.ActivationFoodCost, effect.Amount))
                        {
                            break;
                        }

                        if (!Driver.Finished)
                        {
                            GoldfishEffects.ApplyEffect(_player, effect, permanent);
                        }

                        stack?.FinishModelAction();
                        used++;
                        continue;
                    }

                    if (effect.Kind == EffectKind.SacrificeArtifactForCounter)
                    {
                        if (!TrySacrificeForCounter(permanent, effect))
                        {
                            break;
                        }

                        stack?.FinishModelAction();
                        used++;
                        continue;
                    }

                    if (effect.Kind == EffectKind.ArtifactSearch)
                    {
                        if (!TradeArtifact(permanent))
                        {
                            break;
                        }

                        stack?.FinishModelAction();
                        used++;
                        continue;
                    }

                    int deploy = effect.Kind == EffectKind.DeployFromHand ? ChooseDeployment(cost.Generic + cost.Symbols.Count) : -1;
                    if (effect.Kind == EffectKind.DeployFromHand && deploy < 0)
                    {
                        break;
                    }

                    reserve = Driver.KeepsReserveUntapped ? TableReserve() : reserve ?? Reserve(_player.Mana.Available);
                    bool doubling = effect.Kind == EffectKind.DoubleCreatureCounters;
                    bool tapDrain = effect is { Kind: EffectKind.OpponentLifeLoss, ActivationTaps: true, DrainLifeGain: > 0 };
                    if ((doubling || tapDrain || effect.PrintedActivation is not null || effect.ActivationForeshadowCost > 0
                        || effect.Kind is EffectKind.Proliferate or EffectKind.ShuffleExile or EffectKind.ReorderLibrary or EffectKind.DrawThenTop
                            or EffectKind.Harness)
                        && Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } models } seat)
                    {
                        bool finish = false;
                        if ((doubling && !ShouldDoubleCounters(seat, out finish))
                            || !models.ActivatePaidEffect(seat, permanent, effect, cost, reserve))
                        {
                            break;
                        }
                        used++;
                        if (finish)
                        {
                            seat.TryCounterDamageFinish();
                            break;
                        }
                        continue;
                    }

                    if (!_player.PayActivatedEffect(permanent, effect, cost, reserve, spend: true, effectLife: LifeLoss(effect)))
                    {
                        break;
                    }

                    used++;
                    if (deploy >= 0)
                    {
                        GoldfishCard card = _player.Card(deploy);
                        int counters = DistinctLandNames();
                        _player.Hand.Remove(deploy);
                        _player.Resolve(deploy, charge: (card.Types & CardType.Spacecraft) != 0 ? counters : 0,
                            powerCounters: card.IsCreature ? counters : 0);
                    }
                    else
                    {
                        if (tapDrain && _player.CanDrawFromLifeGain(effect.DrainLifeGain))
                        {
                            _player.Mana.PrepareDescendDraw(reserve);
                            if (Driver.Finished)
                            {
                                return;
                            }
                        }

                        GoldfishEffects.ApplyEffect(_player, effect, permanent);
                    }
                    stack?.FinishModelAction();
                }
            }

            if (used > 0 && stack is { UseCardModels: true })
            {
                (_activationCounts ??= new())[permanent] = used;
            }
        }
    }

    // Outside an explicit combo, conserve mana once the current attack is lethal or each
    // growing creature already hits for a full life total. Counter damage can be divided among opponents.
    private bool ShouldDoubleCounters(TableGame.Seat seat, out bool finish)
    {
        finish = false;
        // If the damage is already funded, adding counters cannot remove a targeting restriction.
        if (_player.HasCounterDamage && TableGame.FindLethalOutlet(seat) is not null)
        {
            return false;
        }

        // Doubling a large investigator creates a separate token trigger for each counter.
        var investigator = _player.Board.Find(piece => !piece.Removed && piece.Creature && piece.PowerCounters >= PodRules.StartingLife
            && GoldfishPlayer.InvestigatesFromCounters(piece));
        if (investigator is not null && _player.Board.Exists(piece => !piece.Removed && piece.Card.Effects.Any(effect =>
            GoldfishPlayer.IsTokenCounter(effect) && piece.IsActive(effect))))
        {
            finish = _player.HasCounterDamage && seat.Game.CanFinishAfterDoubling(seat, investigator);
            return finish;
        }

        double largest = 0;
        foreach (var opponent in seat.Game.Seats)
        {
            if (opponent != seat && opponent.Loss is null)
            {
                largest = Math.Max(largest, opponent.Life);
            }
        }

        var stats = new GoldfishEffects.BoardStats(_player);
        foreach (var creature in _player.Board)
        {
            if (!creature.Creature || creature.Removed || creature.PowerCounters <= 0)
            {
                continue;
            }

            if (TableGame.IsCounterDamageSource(creature.Card) || stats.Power(creature) < largest || creature.HasTrample)
            {
                return _player.AfterCombat || !TableCombat.CanAttackForLethal(seat);
            }
        }
        return false;
    }

    /// <summary>Attempts a supported sacrifice activation that puts a counter on a creature.</summary>
    private bool TrySacrificeForCounter(GoldfishPlayer.Permanent source, Effect effect)
    {
        GoldfishPlayer.Permanent? target = _player.Board
            .Where(candidate => candidate.Creature && !candidate.Removed && GoldfishCounterEngineCards.CanTargetForCounter(source, candidate))
            .OrderByDescending(GoldfishPlayer.InvestigatesFromCounters)
            .ThenByDescending(candidate => candidate.Power)
            .FirstOrDefault();
        if (target is null)
        {
            return false;
        }

        if (!TrySacrificeCounterResource(target))
        {
            GoldfishPlayer.Permanent? artifact = _player.Board.Find(candidate => candidate != source && candidate != target
                && candidate.Artifact && candidate.ResourceToken is null && !candidate.Removed
                && !_player.IsCommander(candidate.Id) && !IsPiece(candidate.Id)
                && ((candidate.Id == -1 && candidate.Creature) || (!candidate.Creature && !candidate.Card.IsModelled)));
            if (artifact is null)
            {
                return false;
            }

            _player.Remove(artifact);
        }

        (Driver as TableGame.Seat)?.Game.StackPilot?.FinishModelAction();
        if (!Driver.Finished)
        {
            GoldfishEffects.ApplyEffect(_player, effect, source, eventTarget: target);
        }

        return true;
    }

    /// <summary>Pays a supported counter ability by sacrificing a suitable resource token.</summary>
    private bool TrySacrificeCounterResource(GoldfishPlayer.Permanent target)
    {
        ReadOnlySpan<GoldfishTokenType> types = [GoldfishTokenType.Food, GoldfishTokenType.Blood, GoldfishTokenType.Clue, GoldfishTokenType.Treasure];
        foreach (GoldfishTokenType type in types)
        {
            if (target.ResourceToken != type && _player.TrySacrificeTokens(type, 1))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Chooses an eligible artifact creature to trade for a supported library artifact.</summary>
    private bool TradeArtifact(GoldfishPlayer.Permanent source)
    {
        GoldfishPlayer.Permanent? sacrifice = null;
        foreach (GoldfishPlayer.Permanent candidate in _player.Board)
        {
            if (!candidate.Creature || (candidate.Card.Types & CardType.Artifact) == 0
                || _player.IsCommander(candidate.Id) || IsPiece(candidate.Id) || candidate.Charge > 0)
            {
                continue;
            }

            if (sacrifice is null || candidate.Card.ManaValue < sacrifice.Card.ManaValue
                || (candidate.Card.ManaValue == sacrifice.Card.ManaValue
                    && (candidate.Tapped != sacrifice.Tapped ? candidate.Tapped : Compare(candidate.Id, sacrifice.Id) < 0)))
            {
                sacrifice = candidate;
            }
        }

        if (sacrifice is null || Search.FindArtifactUpgrade(sacrifice.Card.ManaValue) is not int target)
        {
            return false;
        }

        _player.Tap(source);
        _player.Remove(sacrifice);
        if (!Driver.Finished)
        {
            Search.PutArtifactUpgrade(target);
        }

        return true;
    }

    /// <summary>Attempts useful creature tap abilities while respecting reserved mana.</summary>
    internal void ActivateCreatureTaps()
    {
        if (!_player.HasCreatureTapActivations)
        {
            return;
        }

        foreach (var source in _player.Board.ToArray())
        {
            foreach (Effect effect in source.Card.Effects)
            {
                if (effect.ActivationSubtype is not { } subtype || source.Charge < effect.MinimumCharge)
                {
                    continue;
                }

                for (int used = 0; used < 5 && !Driver.Finished && !source.Removed; used++)
                {
                    var crew = _player.Board.Where(creature => creature.Creature && !creature.Tapped
                        && creature.Card.HasCreatureSubtype(subtype))
                        .Take(effect.ActivationCreatures).ToArray();
                    int target = crew.Length == effect.ActivationCreatures ? Search.FindSpacecraft() : -1;
                    if (target < 0 || (Driver.KeepsReserveUntapped && !CanTapWithReserve(crew.Select(creature => creature.Id).ToArray())))
                    {
                        break;
                    }

                    foreach (var creature in crew)
                    {
                        _player.Tap(creature);
                    }
                    Search.PutChargedSpacecraft(target, effect.Amount);
                }
            }
        }
    }

    /// <summary>Chooses the eligible card to deploy through the supported special casting route.</summary>
    private int ChooseDeployment(int activationMana)
    {
        int best = -1;
        double bestValue = activationMana;
        foreach (int id in _player.Hand)
        {
            GoldfishCard card = _player.Card(id);
            if ((card.IsCreature || (card.Types & CardType.Spacecraft) != 0) && card.ManaValue > bestValue)
            {
                best = id;
                bestValue = card.ManaValue;
            }
        }

        return best;
    }

    /// <summary>Cycles cards with lower current value than the new draw when payment is available.</summary>
    internal void Cycle(bool usedLandDrop)
    {
        if (!_player.HasCycling || Driver.Finished || _player.TopCard < 0)
        {
            return;
        }

        int lands = 0;
        int nextMana = _player.Mana.Treasure;
        foreach (var source in _player.Board)
        {
            if (source.Land)
            {
                lands++;
                nextMana += source.LandMana.Amount;
            }
            else
            {
                nextMana += Math.Max(source.Card.PermanentMana.Amount, source.Card.SacrificeMana.Amount);
            }
        }
        nextMana += _player.Hand.Any(id => _player.Card(id).HasLandFace) ? 1 : 0;

        for (int used = 0; used < 5 && !Driver.Finished && _player.TopCard >= 0; used++)
        {
            int index = _player.Hand.FindIndex(id =>
            {
                GoldfishCard card = _player.Card(id);
                return card.CyclingCost is { } cost
                    && (card.IsLand ? usedLandDrop && lands >= 5 : !card.CastingCost.IsPayable || card.ManaValue > nextMana)
                    && _player.Mana.Pay(cost, spend: false, reserve: TableReserve());
            });
            if (index < 0)
            {
                break;
            }

            int target = _player.Hand[index];
            if (!_player.Mana.Pay(_player.Card(target).CyclingCost!, reserve: TableReserve()))
            {
                break;
            }

            _player.DiscardCard(target);
            if (!Driver.Finished)
            {
                _player.Draw(1);
            }
        }
    }

    /// <summary>Checks whether the permanent can attack for a modeled lethal result this turn.</summary>
    private bool WouldAttackForLethal(GoldfishPlayer.Permanent permanent)
    {
        if (!_player.CanDeclareAttacker(permanent))
        {
            return false;
        }

        int power = GoldfishEffects.Power(_player, permanent);
        return Driver.WouldAttackForLethal(permanent, power);
    }

    /// <summary>Reports whether casting this spell enables a beneficial optional hand exchange.</summary>
    internal bool? CanExchangeHand(int id, GoldfishCard card)
    {
        foreach (var rule in card.Rules)
        {
            if (rule.Actions is [{ Action: GoldfishOperation.ExchangeHand } action])
            {
                return _player.WantsHandExchange(_player.Hand.Count - (_player.Hand.Contains(id) ? 1 : 0), action.Count);
            }
        }
        return null;
    }

    // Forecast enough mana to produce an effect, then use spare mana up to the
    // configured cap at announcement. Explicit casts can still choose to find nothing.
    private bool IncludeSearchMinimum(int id, GoldfishCard card, ref Cost cost)
    {
        if (card.VariableSearch is not { } search)
        {
            return true;
        }
        int x = MinimumSearchX(search);
        if (x > search.MaxX || (x > 0 && _player.PlaysFreeFromExile(id)))
        {
            return false;
        }
        cost = cost with { Generic = cost.Generic + x };
        return true;
    }

    private int MinimumSearchX(CreatureSearch search)
    {
        int minimum = search.TeamThreshold is int threshold && _player.Board.Exists(piece => piece.Creature && !piece.Removed)
            ? threshold : int.MaxValue;
        foreach (int id in _player.Library)
        {
            ConsiderCreature(id);
        }
        if (search.Graveyard)
        {
            foreach (int id in _player.Graveyard)
            {
                ConsiderCreature(id);
            }
        }
        return minimum;

        void ConsiderCreature(int id)
        {
            var card = _player.Card(id);
            if (card.IsCreature && card.ManaValue < minimum)
            {
                minimum = (int)Math.Ceiling(card.ManaValue);
            }
        }
    }

    /// <summary>Ranks a spell by its current role, interaction value, or combo priority.</summary>
    internal int Score(int id, GoldfishCard card)
    {
        if (card.SpellMode?.Action == GoldfishSpellAction.GrantDeathReturn)
        {
            return 0;
        }

        if (card.VariableSweep is not null)
        {
            return PlanSweep(id, SweepPayment.Score, card.CastingCost).X > 0 ? 800 : 0;
        }

        if (CanExchangeHand(id, card) is bool exchange)
        {
            return exchange ? 500 : 0;
        }

        if (card.SpellMode is { Action: not GoldfishSpellAction.SearchToHand } mode)
        {
            if (mode.HasRemoval && Driver is TableGame.Seat)
            {
                return Driver.InteractionScore(card) ?? 0;
            }
            return !_player.TrySelectSpellTarget(card, out _) ? 0 : mode.Action == GoldfishSpellAction.Draw ? 500 : 300;
        }

        if (Driver.InteractionScore(card) is int interactionScore)
        {
            return interactionScore;
        }

        if (Driver.Turn <= 5 && IsMana(card))
        {
            return 700 + card.PermanentMana.Amount + card.LandsToBattlefield;
        }

        if (id < _player.CommanderCount)
        {
            return 600;
        }

        foreach (Effect effect in card.Effects)
        {
            if (effect.Kind == EffectKind.Draw && CanApply(effect))
            {
                return 500;
            }
        }

        if (card.Search is not null || card.VariableSearch is not null)
        {
            return 400;
        }

        // The linked token is worth casting an otherwise blank card, only from the library.
        bool contributes = IsMana(card) || HasHelpfulApproximation(card) || _player.HistoricTopSource(id) is not null;
        return IsPiece(id) ? 350 : Math.Max(Threat(card), contributes ? 1 : 0);
    }

    /// <summary>Checks for an approximate effect that can contribute to the pilot's plan.</summary>
    private static bool HasHelpfulApproximation(GoldfishCard card) =>
        card.HasApproximateEffects && card.Effects.Any(effect =>
            effect.Kind != EffectKind.LifeLoss && effect.Approximation is not null && CanApply(effect));

    /// <summary>Checks whether an approximate effect has a positive outcome in its supported range.</summary>
    private static bool CanApply(Effect effect) =>
        effect.Approximation is not { } approximation
        || (approximation.Chance > 0
            && (approximation.Base > 0 || (approximation.Input is not null && approximation.PerInput > 0)));

    /// <summary>Estimates a card's proactive pressure from its body and modeled effects.</summary>
    internal static int Threat(GoldfishCard card)
    {
        int score = card.IsCreature || card.Station?.CreatureTier is not null
            ? (card.IsCreature ? 10 : 8) + card.Power * 3 + (card.IsEvasive ? 2 : 0) + (card.HasHaste ? 1 : 0)
            : card.Station is not null ? 1 : 0;
        score += card.CounterMultiplier > 1 ? 15 : 0;
        foreach (Effect effect in card.Effects)
        {
            if (!CanApply(effect))
            {
                continue;
            }

            score += effect.Kind switch
            {
                EffectKind.Tokens => 10 + effect.Amount * effect.TokenPower * 3,
                EffectKind.OpponentLifeLoss or EffectKind.TargetOpponentLifeLoss or EffectKind.DamageAnyTarget => 10 + effect.Amount * 5,
                EffectKind.LifeGain => effect.Amount,
                EffectKind.Discover => 10 + effect.Amount,
                EffectKind.RevealLandOrDraw or EffectKind.ArtifactSearch => 15,
                EffectKind.AdditionalLand => 15,
                EffectKind.TeamPump => 10 + effect.Amount * 3,
                EffectKind.Treasure => effect.Amount * 5,
                EffectKind.SpellsCostLess => effect.Amount,
                _ => 0,
            };
        }

        return Math.Min(349, card.SimulationNote is null ? score : Math.Max(1, score));
    }

    /// <summary>Returns the mana cost to hold when the table policy wants to retain an answer.</summary>
    internal Cost? TableReserve(int excluded = -1) =>
        Driver.KeepsReserveUntapped && Driver.ShouldHoldAnswers ? Reserve(_player.Mana.Available, excluded) : null;

    /// <summary>Checks whether tapping the specified sources would preserve the current table reserve.</summary>
    internal bool CanTapWithReserve(ReadOnlySpan<int> unavailable) =>
        CanTapWithReserve(unavailable, TableReserve());

    /// <summary>Tests an explicit reserve with the specified mana sources excluded.</summary>
    internal bool CanTapWithReserve(ReadOnlySpan<int> unavailable, Cost? reserve) =>
        reserve is null || _player.Mana.Pay(reserve, spend: false, unavailable: unavailable, untappedOnly: true);

    /// <summary>Chooses the answer cost to preserve from the mana currently available.</summary>
    internal Cost? Reserve(int available, int excluded = -1)
    {
        if (!Driver.ShouldHoldAnswers)
        {
            return null;
        }

        Cost? cost = null;
        int reserve = int.MaxValue;
        foreach (int id in _player.Hand)
        {
            if (id == excluded || _player.PaysNoManaWithCommander(id))
            {
                continue;
            }

            GoldfishCard card = _player.Card(id);
            Cost answerCost = _player.CostToPay(id, out int tax);
            int amount = (int)GoldfishPlayer.ManaNeeded(answerCost, tax);
            if (Driver.CanReserveFor(card, amount, available) && amount < reserve
                && _player.Mana.Pay(answerCost, tax, spend: false, untappedOnly: Driver.KeepsReserveUntapped))
            {
                reserve = amount;
                cost = tax == 0 ? answerCost : answerCost with { Generic = answerCost.Generic + tax };
            }
        }

        return cost;
    }

    /// <summary>Checks whether adding a mana source unlocks a spell the pilot wants to cast.</summary>
    private bool EnablesSpell(Mana land)
    {
        foreach (int id in _player.Hand)
        {
            GoldfishCard card = _player.Card(id);
            if (!card.IsLand && IsModelledForDriver(card) && _player.Mana.Enables(_player.CostToPay(id, out int tax), land, tax))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Collects the colors the pilot can already produce from its lands.</summary>
    internal ManaColor LandColors()
    {
        ManaColor colors = ManaColor.None;
        foreach (var permanent in _player.Board)
        {
            if (permanent.Land)
            {
                colors |= permanent.LandMana.Colors;
            }
        }

        return colors;
    }

    /// <summary>Counts distinct land names among the pilot's lands.</summary>
    internal int DistinctLandNames()
    {
        int names = 0;
        for (int i = 0; i < _player.Board.Count; i++)
        {
            GoldfishPlayer.Permanent land = _player.Board[i];
            if (!land.Land)
            {
                continue;
            }

            int earlier = 0;
            while (earlier < i && (!_player.Board[earlier].Land
                || !land.Card.Name.Equals(_player.Board[earlier].Card.Name, StringComparison.OrdinalIgnoreCase)))
            {
                earlier++;
            }

            if (earlier == i)
            {
                names++;
            }
        }

        return names;
    }

    /// <summary>Identifies cards that provide mana or develop the mana base.</summary>
    private static bool IsMana(GoldfishCard card) => card.PermanentMana.Amount > 0 || card.IsRitual
        || card.SacrificeMana.Amount > 0 || card.LandsToBattlefield + card.LandsToHand > 0;

    /// <summary>Filters out cards that lack a supported proactive casting role.</summary>
    internal static bool IsCastable(GoldfishPlayer player, GoldfishCard card) =>
        !card.IsLand && !card.HasLandFace && card.CastingCost.IsPayable && !card.IsRitual
        && !IsHeldAnswer(card) && player.TrySelectSpellTarget(card, out _) && player.Driver.InteractionScore(card) is null;

    /// <summary>Identifies a spell the pilot should retain for a response.</summary>
    internal static bool IsHeldAnswer(GoldfishCard card) => card.SpellMode?.Action == GoldfishSpellAction.GrantDeathReturn
        || !card.IsPermanent && (card.SpellMode is null or { HasRemoval: true })
        && (card.CombatResponse || card.Answers != Answer.None || card.IsTargetedRemoval || card.TableInteraction.Kind == TableRemoval.Kind.PlayerBounce);
}
