using System.Numerics;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Chooses the pilot's spells, mana uses, and other modeled actions.</summary>
internal sealed class GoldfishPolicy
{
    private readonly GoldfishPlayer _player;
    private readonly GoldfishCombos _combos;
    private readonly bool _hasComboAttempts;
    private readonly GoldfishChooser? _chooser;
    private bool _held;
    private int _decisionNumber;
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
    internal void StartTurn() => _held = false;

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
    internal bool PlayLand()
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
            if (topCard.IsLand && (best < 0 || (_player.Card(best).LandMana.Colors & ~(colors | topCard.LandMana.Colors)) == 0))
            {
                _player.PlayLandFromTop(top, historicPermission);
                return true;
            }
        }

        return _player.PlayExiledLand() || EnterLandFromHand(best, tapped: false);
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

            if (card.EntersUntapped && card.LandMana != previous)
            {
                previous = card.LandMana;
                enables = EnablesSpell(previous);
            }

            int value = (card.IsLand ? 100 : 0)
                + (card.EntersUntapped && enables ? 40 : 0)
                + 2 * BitOperations.PopCount((uint)(card.LandMana.Colors & ~colors))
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

        if (_held && !exileOnly)
        {
            return GoldfishCastResult.Hold;
        }

        List<CastOption>? options = _chooser is not null && !exileOnly && !convokeOnly ? [] : null;
        int available = _player.Mana.Available;
        Cost? reserve = Reserve(available);
        int best = FindSpell(available, reserve, useRituals: false, out _, out var target, exileOnly, convokeOnly, options);
        List<int>? rituals = null;
        if (best < 0 && !_held && HasRitualInHand())
        {
            best = FindSpell(available, reserve, useRituals: true, out rituals, out target, exileOnly, convokeOnly, options);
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
                    rituals = candidate.Rituals;
                    target = candidate.Target;
                    break;
                }
            }
        }

        GoldfishPlayer.Permanent? historicPermission = _player.HistoricTopSource(best);
        if (rituals is not null)
        {
            Cost payoff = _player.CostToPay(best, out int payoffTax);
            if (!_player.Mana.CastRituals(rituals, payoff, payoffTax,
                reserve: Driver.KeepsReserveUntapped ? SpellReserve(best, reserve) : null, payoffId: best, payoffTarget: target)
                || Driver.Finished)
            {
                return ProgressAfterPayment(available);
            }
        }

        if (best < 0 || (historicPermission is not null && _player.HistoricTopSource(best) != historicPermission))
        {
            return CastProgress(_player.CardsTakenFromOrigin != cardsTaken);
        }

        GoldfishCard spell = _player.Card(best);
        Cost? castReserve = Driver.KeepsReserveUntapped ? ReserveForCast(best, spell, reserve) : null;
        int ballistaX = Driver is TableGame.Seat && TableGame.IsWalkingBallista(spell)
            ? LargestWalkingBallistaX(best, castReserve)
            : 1;
        Cost cost = _player.CostToPay(best, out int tax, out _, walkingBallistaX: ballistaX);
        bool chosenSweep = TableChosenSweep.NeedsLifeChoice(_player, spell);
        if (!chosenSweep)
        {
            if (rituals is not null)
            {
                // Rituals can change the board before the follow-up spell is paid for.
                target = default;
                if (PlanOverload(best, spell, castReserve) is { } alternate)
                {
                    target = alternate.Target;
                }
                else if (!TryInteraction(spell, ref target))
                {
                    return CastProgress(_player.CardsTakenFromOrigin != cardsTaken);
                }

                if (!_player.Mana.Pay(_player.CostToPay(best, out int ritualTax), ritualTax,
                    spend: false, reserve: SpellReserve(best, reserve),
                    effectLife: GoldfishCastForecast.LifeLoss(_player, best, target)))
                {
                    return CastProgress(_player.CardsTakenFromOrigin != cardsTaken);
                }
            }

            if (target.Removal.Kind == TableRemoval.Kind.OpponentsBounce)
            {
                cost = _player.CostToPay(best, out tax, out _, alternativeCost: spell.TableInteraction.OverloadCost);
            }
        }

        int lifeLoss = GoldfishCastForecast.LifeLoss(_player, best, target, walkingBallistaX: ballistaX);
        bool paid = chosenSweep
            ? _player.Mana.PaySweep(best, out target, cost, tax, spend: true, reserve: castReserve,
                effectLife: lifeLoss, convoke: spell.HasConvoke)
            : _player.Mana.Pay(cost, tax, effectLife: lifeLoss, reserve: castReserve, convoke: spell.HasConvoke);
        if (!paid)
        {
            return CastProgress(_player.CardsTakenFromOrigin != cardsTaken);
        }

        _player.Cast(best, target: target, paidSweep: spell.TableInteraction.Kind == TableRemoval.Kind.Sweep,
            historicPermission: historicPermission, walkingBallistaX: ballistaX);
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
        TableRemoval.Target bestTarget = default;
        int bestScore = 0;
        var commanders = Enumerable.Range(0, _player.CommanderCount).Where(id => !_player.CommanderInPlay[id]);
        foreach (int id in commanders.Concat(_player.Hand))
        {
            GoldfishCard card = _player.Card(id);
            // This activation spends a card on its own, before a variable sweep's X can be validated.
            if (TableChosenSweep.IsVariable(card) || !CanConsider(id, card, out var target))
            {
                continue;
            }

            int score = Score(id, card, target);
            if (score <= 0 || score < bestScore || (score == bestScore && Compare(id, best) >= 0))
            {
                continue;
            }

            Cost cost = _player.CostToPay(id, out int tax);
            if (_player.Mana.CanPayAfterDiscardMana(cost, tax, ReserveForCast(id, card, reserve), id, castTarget: target))
            {
                best = id;
                bestTarget = target;
                bestScore = score;
            }
        }

        if (best < 0)
        {
            return false;
        }

        var spell = _player.Card(best);
        var targetCost = _player.CostToPay(best, out int targetTax);
        return _player.Mana.TryActivateDiscardManaFor(targetCost, targetTax, ReserveForCast(best, spell, reserve), best,
            castTarget: bestTarget);
    }

    /// <summary>Finds the largest payable Ballista X while preserving the selected reserve.</summary>
    private int LargestWalkingBallistaX(int id, Cost? reserve)
    {
        int lifeLoss = GoldfishCastForecast.LifeLoss(_player, id, walkingBallistaX: 1);
        int low = 1;
        int high = Math.Max(1, _player.Mana.Available);
        while (low < high)
        {
            int candidate = low + ((high - low + 1) / 2);
            Cost cost = _player.CostToPay(id, out int tax, out _, candidate);
            if (_player.Mana.Pay(cost, tax, spend: false, reserve: reserve, effectLife: lifeLoss))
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

    /// <summary>Retains a spell choice's target and any rituals needed for payment.</summary>
    private readonly record struct CastOption(GoldfishOption Option, List<int>? Rituals, TableRemoval.Target Target);

    /// <summary>Searches eligible casting origins for the best affordable spell or chooser options.</summary>
    private int FindSpell(int available, Cost? reserve, bool useRituals, out List<int>? rituals,
        out TableRemoval.Target bestTarget, bool exileOnly, bool convokeOnly, List<CastOption>? options)
    {
        int best = -1;
        int bestScore = 0;
        bestTarget = default;
        rituals = null;
        if (!exileOnly)
        {
            for (int id = 0; id < _player.CommanderCount; id++)
            {
                if (!_player.CommanderInPlay[id])
                {
                    Consider(id, available, reserve, useRituals, ref best, ref bestScore, ref rituals, ref bestTarget, convokeOnly, options);
                }
            }

            foreach (int id in _player.Hand)
            {
                Consider(id, available, reserve, useRituals, ref best, ref bestScore, ref rituals, ref bestTarget, convokeOnly, options);
            }

            IReadOnlyList<int> graveyard = _player.Graveyard;
            for (int i = 0; i < graveyard.Count; i++)
            {
                int id = graveyard[i];
                if (_player.FlashbackCost(id, _player.Card(id)) is not null)
                {
                    Consider(id, available, reserve, useRituals, ref best, ref bestScore, ref rituals, ref bestTarget, convokeOnly, options);
                }
            }

            foreach (int id in _player.WarpedExile)
            {
                Consider(id, available, reserve, useRituals, ref best, ref bestScore, ref rituals, ref bestTarget, convokeOnly, options);
            }

            int top = _player.TopCard;
            if (_player.HistoricTopSource(top) is not null)
            {
                Consider(top, available, reserve, useRituals, ref best, ref bestScore, ref rituals, ref bestTarget, convokeOnly, options);
            }
        }

        IReadOnlyList<int> exiled = _player.PlayableExile;
        for (int i = 0; i < exiled.Count; i++)
        {
            Consider(exiled[i], available, reserve, useRituals, ref best, ref bestScore, ref rituals, ref bestTarget, convokeOnly, options);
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
        ref int best, ref int bestScore, ref List<int>? rituals, ref TableRemoval.Target bestTarget,
        bool convokeOnly, List<CastOption>? options)
    {
        GoldfishCard card = _player.Card(id);
        if ((convokeOnly && !card.HasConvoke) || !CanConsider(id, card))
        {
            return;
        }

        reserve = ReserveForCast(id, card, reserve);
        var overload = !useRituals ? PlanOverload(id, card, reserve) : null;
        Cost cost = _player.CostToPay(id, out int tax, out bool discounted);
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

        if (!card.HasConvoke && !useRituals && manaNeeded > available)
        {
            return;
        }

        bool chosenSweep = TableChosenSweep.NeedsLifeChoice(_player, card);
        TableRemoval.Target target = overload?.Target ?? default;
        if (!chosenSweep && !overload.HasValue && !TryInteraction(card, ref target))
        {
            return;
        }

        int score = overload.HasValue || (TableChosenSweep.IsVariable(card) && Driver is TableGame.Seat) ? 800 : Score(id, card, target);
        if (score <= 0)
        {
            return;
        }

        bool improves = score > bestScore || (score == bestScore && Compare(id, best) < 0);
        if (options is null && !improves)
        {
            return;
        }

        // Run the costly life-loss forecast only after checking eligibility and priority.
        Span<int> manaLeft = stackalloc int[1];
        if (!TrySpellPayment(id, card, target, cost, tax, reserve, useRituals, chosenSweep, out var plan, options is null ? default : manaLeft))
        {
            return;
        }

        options?.Add(new CastOption(new GoldfishOption(id, card.Name, manaLeft[0]), plan, target));
        if (!improves)
        {
            return;
        }

        rituals = plan;
        bestTarget = target;
        best = id;
        bestScore = score;
    }

    /// <summary>Tests direct payment or finds a ritual plan while preserving the chosen reserve.</summary>
    private bool TrySpellPayment(int id, GoldfishCard card, TableRemoval.Target target, Cost cost, int tax, Cost? reserve, bool useRituals,
        bool chosenSweep, out List<int>? rituals, Span<int> manaLeft = default)
    {
        int lifeLoss = GoldfishCastForecast.LifeLoss(_player, id, target);
        rituals = null;
        if (useRituals)
        {
            // A ritual can consume a pending copy before the follow-up spell is cast.
            int directLoss = Driver.Life > lifeLoss ? lifeLoss : 0;
            rituals = _player.Mana.PlanRituals(cost, tax, reserve, excluded: id, effectLife: directLoss,
                manaLeft: manaLeft, chosenSweep: chosenSweep, followupTarget: target);
            return rituals is not null;
        }

        return chosenSweep
            ? _player.Mana.PaySweep(id, out _, cost, tax, spend: false, reserve: reserve,
                effectLife: lifeLoss, convoke: card.HasConvoke, manaLeft: manaLeft)
            : _player.Mana.Pay(cost, tax, spend: false, reserve: reserve, effectLife: lifeLoss,
                convoke: card.HasConvoke, manaLeft: manaLeft);
    }

    /// <summary>Finds a legal overload target and tests the alternative casting cost.</summary>
    private (TableRemoval.Target Target, Cost Cost, int Tax)? PlanOverload(int id, GoldfishCard card, Cost? reserve)
    {
        if (card.TableInteraction.OverloadCost is not { } overload || Driver.FindOverload(card) is not { Caster: not null } target)
        {
            return null;
        }

        Cost cost = _player.CostToPay(id, out int tax, out _, alternativeCost: overload);
        return _player.Mana.Pay(cost, tax, spend: false, reserve: reserve, effectLife: GoldfishCastForecast.LifeLoss(_player, id, target))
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
    internal bool WantsFreeCast(int id, GoldfishCard card) =>
        IsModelledForDriver(card)
        && CanConsider(id, card, out var target, free: true, chosenSweep: TableChosenSweep.NeedsLifeChoice(_player, card))
        && Score(id, card, target) > 0
        && (!TableChosenSweep.NeedsLifeChoice(_player, card)
            || TableChosenSweep.ChooseAfterPayment(_player, id, Driver.Life).Removal.Kind == TableRemoval.Kind.Sweep);

    /// <summary>Checks whether the card has a role or interaction recognized by this driver.</summary>
    private bool IsModelledForDriver(GoldfishCard card) =>
        card.IsModelled || Driver.SupportsInteraction(card);

    /// <summary>Checks whether the card is eligible for normal spell selection.</summary>
    private bool CanConsider(int id, GoldfishCard card) =>
        !card.IsLand
        // Why: A ritual can forecast zero mana and still belongs to the ritual planner.
        && _player.RitualForecast(card) == default
        && Driver.CanPlay(card)
        && card.Name != "Teferi's Protection"
        && (!IsPiece(id) || card.IsPermanent || card.Name == "Revival // Revenge");

    /// <summary>Checks the target and life budget for casts that bypass normal payment selection.</summary>
    private bool CanConsider(int id, GoldfishCard card, out TableRemoval.Target target, bool free = false,
        bool chosenSweep = false)
    {
        target = default;
        return CanConsider(id, card)
            && (chosenSweep || TryInteraction(card, ref target))
            // Why: Run the costly life-loss forecast last.
            && Driver.Life > GoldfishCastForecast.LifeLoss(_player, id, target, walkingBallistaX: free ? 0 : 1);
    }

    /// <summary>Skips target selection for cards without a table interaction.</summary>
    private bool TryInteraction(GoldfishCard card, ref TableRemoval.Target target) =>
        card.TableInteraction.Kind == TableRemoval.Kind.None && !TableChosenSweep.IsSpecial(card)
        || Driver.ChooseInteraction(card, ref target);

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
            if (card.WarpCost is { } cost && _player.MayCast(id) && CanConsider(id, card, out var target)
                && _player.Mana.Pay(cost, reserve: reserve, effectLife: GoldfishCastForecast.LifeLoss(_player, id, target)))
            {
                return _player.Cast(id, target: target) ? _player.Board.Find(permanent => permanent.Id == id) : null;
            }
        }

        return null;
    }

    /// <summary>Chooses supported permanent abilities and pays their modeled activation costs.</summary>
    internal void Activate()
    {
        _player.ActivateCardModels();
        if (!_player.HasActivations)
        {
            return;
        }

        Cost? reserve = Reserve(_player.Mana.Available);
        foreach (var permanent in _player.Board.ToArray())
        {
            int used = 0;
            foreach (Effect effect in permanent.Card.Effects)
            {
                if (effect.ActivationCost is not { } cost || permanent.Charge < effect.MinimumCharge)
                {
                    continue;
                }

                bool sacrificesSource = effect.SacrificesSource;
                if (sacrificesSource && (permanent.Id < 0 || _player.IsCommander(permanent.Id) || IsPiece(permanent.Id)))
                {
                    continue;
                }

                ReadOnlySpan<int> unavailable = effect.ActivationTaps || sacrificesSource ? [permanent.Id] : [];
                while (used < 5 && !Driver.Finished && !permanent.Removed
                    && permanent.ForeshadowCounters >= effect.ActivationForeshadowCost
                    && (!effect.ActivationTaps || (!permanent.Tapped && _player.Ready(permanent)
                        && (_player.TapIsFree(permanent) || !WouldAttackForLethal(permanent)))))
                {
                    if (effect.Kind == EffectKind.Proliferate && !_player.WouldProliferateChangeAnything())
                    {
                        break;
                    }

                    if (effect.Kind == EffectKind.DoubleCreatureCounters
                        && !_player.Board.Exists(creature => creature.Creature && !creature.Removed && creature.PowerCounters > 0))
                    {
                        break;
                    }

                    if (effect.Kind == EffectKind.TargetCharge && GoldfishStation.ChooseChargeTarget(_player) is null)
                    {
                        break;
                    }

                    if (effect.Kind == EffectKind.SacrificeFoodForDraw)
                    {
                        if (_player.TopCard < 0 || !_player.TryPayTookFood(3))
                        {
                            break;
                        }

                        if (!Driver.Finished)
                        {
                            GoldfishEffects.ApplyEffect(_player, effect, permanent);
                        }

                        used++;
                        continue;
                    }

                    if (effect.Kind == EffectKind.SacrificeArtifactForCounter)
                    {
                        if (!TrySacrificeForCounter(permanent, effect))
                        {
                            break;
                        }

                        used++;
                        continue;
                    }

                    if (effect.Kind == EffectKind.ArtifactSearch)
                    {
                        if (!TradeArtifact(permanent))
                        {
                            break;
                        }

                        used++;
                        continue;
                    }

                    int deploy = effect.Kind == EffectKind.DeployFromHand ? ChooseDeployment(cost.Generic + cost.Symbols.Count) : -1;
                    if (effect.Kind == EffectKind.DeployFromHand && deploy < 0)
                    {
                        break;
                    }

                    reserve = Driver.KeepsReserveUntapped ? TableReserve() : reserve ?? Reserve(_player.Mana.Available);
                    if (!_player.Mana.Pay(cost, reserve: reserve, unavailable: unavailable, effectLife: GoldfishCastForecast.EffectLifeLoss(effect)))
                    {
                        break;
                    }

                    if (sacrificesSource)
                    {
                        _player.ResolveTriggers();
                        if (Driver.Finished || permanent.Removed)
                        {
                            break;
                        }
                    }

                    used++;
                    permanent.ForeshadowCounters -= effect.ActivationForeshadowCost;
                    if (effect.ActivationTaps)
                    {
                        _player.Tap(permanent);
                    }

                    if (sacrificesSource)
                    {
                        if (Driver.Finished || permanent.Removed)
                        {
                            break;
                        }

                        _player.Remove(permanent);
                        if (!Driver.Finished)
                        {
                            GoldfishEffects.ApplyEffect(_player, effect, permanent);
                        }

                        break;
                    }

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
                        if (permanent.Card.Name == "Niv-Mizzet, Ghost Counsel" && effect.ActivationTaps)
                        {
                            _player.Mana.PrepareRevenantDraw();
                            if (Driver.Finished)
                            {
                                return;
                            }
                        }

                        GoldfishEffects.ApplyEffect(_player, effect, permanent);
                    }
                }
            }
        }
    }

    /// <summary>Attempts a supported sacrifice activation that puts a counter on a creature.</summary>
    private bool TrySacrificeForCounter(GoldfishPlayer.Permanent source, Effect effect)
    {
        GoldfishPlayer.Permanent? target = _player.Board
            .Where(candidate => candidate.Creature && !candidate.Removed && GoldfishCounterEngineCards.CanTargetForCounter(source, candidate))
            .OrderByDescending(candidate => candidate.Card.Effects.Any(ability => ability.Kind == EffectKind.InvestigateFromCounters))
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
                        && creature.Card.CreatureSubtypes.Contains(subtype, StringComparer.OrdinalIgnoreCase))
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
                nextMana += source.Card.LandMana.Amount;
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
        if (!permanent.Creature)
        {
            return false;
        }

        int power = GoldfishEffects.Power(_player, permanent);
        return Driver.WouldAttackForLethal(permanent, power);
    }

    /// <summary>Checks whether an optional exchange improves the hand.</summary>
    internal bool? CanExchangeHand(int id, GoldfishCard card) => card.HandExchangeDrawCount > 0
        ? _player.CanExchangeHand(_player.Hand.Count - (_player.Hand.Contains(id) ? 1 : 0), card.HandExchangeDrawCount)
        : null;

    /// <summary>Ranks a spell by its current role, interaction value, or combo priority.</summary>
    internal int Score(int id, GoldfishCard card, TableRemoval.Target? target = null)
    {
        if (CanExchangeHand(id, card) is bool exchange)
        {
            return exchange ? 500 : 0;
        }

        if (Driver is not TableGame.Seat && TableChosenSweep.IsVariable(card))
        {
            return TableChosenSweep.ChooseAfterPayment(_player, id, Driver.Life).Removal.ToughnessLimit is null ? 0 : 800;
        }

        if (Driver.InteractionScore(card, target) is int interactionScore)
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

        if (card.Search is not null)
        {
            return 400;
        }

        return IsPiece(id) ? 350 : Math.Max(Threat(card),
            IsMana(card) || HasHelpfulApproximation(card) || HasHelpfulExactReading(card) ? 1 : 0);
    }

    /// <summary>Checks for useful exact readings that otherwise add no threat score.</summary>
    private static bool HasHelpfulExactReading(GoldfishCard card) =>
        card.Effects.Any(effect => effect.FromReading && effect.Approximation is null && effect.Amount > 0
            && effect.Kind is EffectKind.Food or EffectKind.Investigate or EffectKind.Blood or EffectKind.Scry or EffectKind.Surveil);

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
                EffectKind.OpponentLifeLoss or EffectKind.TargetOpponentLifeLoss => 10 + effect.Amount * 5,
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

        if (score < 1 && (card.SimulationNote is not null
            || (card.IsLand && card.LandEntry.Kind != GoldfishLandEntryKind.None)
            || card.Effects.Any(effect => effect.Trigger is Trigger.LandEnters or Trigger.Magecraft
                or Trigger.OpponentDraws or Trigger.OpponentSecondDraw or Trigger.OpponentNoncreatureCast)))
        {
            return 1;
        }

        return Math.Min(349, score);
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
                colors |= permanent.Card.LandMana.Colors;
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
    private static bool IsMana(GoldfishCard card) => card.PermanentMana.Amount > 0 || card.RitualMana.Amount > 0
        || card.SacrificeMana.Amount > 0 || card.LandsToBattlefield + card.LandsToHand > 0;

    /// <summary>Filters out cards that lack a supported proactive casting role.</summary>
    internal static bool IsCastable(GoldfishPlayer player, GoldfishCard card) =>
        !card.IsLand && !card.HasLandFace && card.CastingCost.IsPayable && card.RitualMana.Amount == 0
        && !IsHeldAnswer(card) && player.Driver.InteractionScore(card) is null;

    /// <summary>Identifies a spell the pilot should retain for a response.</summary>
    internal static bool IsHeldAnswer(GoldfishCard card) => !card.IsPermanent
        && (card.Answers != Answer.None || card.IsTargetedRemoval || card.TableInteraction.Kind == TableRemoval.Kind.PlayerBounce);
}
