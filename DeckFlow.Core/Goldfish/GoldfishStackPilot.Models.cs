using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishStackPilot
{
    internal enum ModelAbility
    {
        None,
        BoardCombo,
        CounterShot,
        DoctorDoom,
        LandFetch,
        Equip,
        EquipPlaneswalker,
        ReturnEnchantedCard,
        SacrificeEnchantedCreature,
        AttackTransform,
        TransformBonus,
        UpkeepTransform,
        CombatExile,
        GainLevel,
    }

    internal void CaptureCastEmblem(GoldfishPlayer owner, Effect effect) =>
        Capture(owner, new Item(-1, Effect: effect));

    internal void CaptureCounters(GoldfishPlayer owner, Permanent source, GoldfishPlayer.CounterSnapshot counters) =>
        Capture(owner, new Item(source.Id, Source: source, StoredCounters: counters));

    internal bool ActivateLevel(TableGame.Seat seat, Permanent source, Effect level)
    {
        if (!CanActivateAtDecision(seat) || !seat.Player.PayLevel(source, level, spend: false))
        {
            return false;
        }
        return AdvanceRoot(() =>
        {
            int id = _stack.Commit(seat.Position, new Item(source.Id, Source: source, Amount: level.Amount, Ability: ModelAbility.GainLevel));
            if (id != 0 && !seat.Player.PayLevel(source, level, spend: true))
            {
                throw new InvalidOperationException("A preflighted Class level payment became unavailable.");
            }
            return id;
        });
    }

    internal bool ActivateLoyalty(TableGame.Seat seat, Permanent source, GoldfishLoyaltyMode mode, Permanent? target, int? opponent = null)
    {
        if (!CanActivateAtDecision(seat) || !seat.Player.CanPayLoyalty(source, mode)
            || !seat.Player.LegalLoyaltyTarget(source, mode, target) || !seat.Player.LegalLoyaltyOpponent(mode, opponent))
        {
            return false;
        }
        return AdvanceRoot(() =>
        {
            int id = _stack.Commit(seat.Position, new Item(source.Id, Source: source, Loyalty: mode, Subject: target, Caster: opponent));
            if (id != 0)
            {
                seat.Player.PayLoyalty(source, mode);
            }
            return id;
        });
    }

    internal void CaptureReanimation(GoldfishPlayer owner, Permanent aura, Permanent? sacrifice = null) =>
        Capture(owner, new Item(aura.Id, Source: aura, Subject: sacrifice,
            Ability: sacrifice is null ? ModelAbility.ReturnEnchantedCard : ModelAbility.SacrificeEnchantedCreature));

    internal bool ActivateEquip(TableGame.Seat seat, Permanent source, Permanent target, Cost cost, Cost? reserve, bool planeswalker)
    {
        if (!CanActivateAtDecision(seat) || !seat.Player.Mana.Pay(cost, spend: false, reserve: reserve))
        {
            return false;
        }
        return AdvanceRoot(() =>
        {
            var mode = planeswalker ? ModelAbility.EquipPlaneswalker : ModelAbility.Equip;
            int id = _stack.Commit(seat.Position, new Item(source.Id, Source: source, Subject: target, Ability: mode));
            if (id != 0 && !seat.Player.Mana.Pay(cost, reserve: reserve))
            {
                throw new InvalidOperationException("A preflighted equip payment became unavailable.");
            }
            return id;
        });
    }

    internal bool ActivateChannel(TableGame.Seat seat, GoldfishPlayer.ChannelChoice choice)
    {
        if (!CanActivateAtDecision(seat) || !seat.Player.CanPayChannel(choice, out var cost))
        {
            return false;
        }
        return AdvanceRoot(() =>
        {
            int id = _stack.Commit(seat.Position, new Item(choice.CardId, Channel: choice));
            if (id != 0)
            {
                seat.Player.PayChannel(choice, cost);
            }
            return id;
        });
    }

    internal bool ActivateLandAbility(TableGame.Seat seat, GoldfishPlayer.LandActivationChoice choice)
    {
        if (!CanActivateAtDecision(seat) || !seat.Player.PayLandActivation(choice, spend: false))
        {
            return false;
        }
        return AdvanceRoot(() => CommitLandAbility(seat, choice));
    }

    // Also used after a legal preflight at priority. The outer priority loop
    // retains ownership of advancing and resolving the new stack object.
    internal int CommitLandAbility(TableGame.Seat seat, GoldfishPlayer.LandActivationChoice choice)
    {
        int id = _stack.Commit(seat.Position, new Item(choice.Source.Id, Source: choice.Source, LandActivation: choice));
        if (id != 0 && !seat.Player.PayLandActivation(choice, spend: true))
        {
            throw new InvalidOperationException("A preflighted land activation payment became unavailable.");
        }
        return id;
    }

    internal bool CanActivateAtDecision(TableGame.Seat seat) => UseCardModels && !_advancing && _stack.Depth == 0
        && !_stack.HasPending && !_stack.Stopped && seat.Position == _active && seat.MainPhase && seat.Loss is null;

    // An earlier model may have queued triggers without advancing to the next priority window.
    internal bool PrepareActivation(TableGame.Seat seat)
    {
        if (_stack.HasPending)
        {
            FinishModelAction();
        }
        return CanActivateAtDecision(seat) && !_game.Finished;
    }

    internal bool ActivateRecovery(TableGame.Seat seat, Permanent source, Effect effect, GoldfishPlayer.GraveyardTarget target)
    {
        if (!CanActivateAtDecision(seat) || !seat.Player.TrySacrificeFoods(effect.ActivationFoodCost, spend: false))
        {
            return false;
        }
        // Count a paid activation even when responses make its target illegal.
        int id = 0;
        AdvanceRoot(() =>
        {
            id = _stack.Commit(seat.Position, new Item(source.Id, Source: source, Effect: effect, GraveyardTarget: target));
            if (id != 0 && !seat.Player.TrySacrificeFoods(effect.ActivationFoodCost, spend: true))
            {
                throw new InvalidOperationException("A preflighted Food payment became unavailable.");
            }
            return id;
        });
        return id != 0;
    }

    internal bool ActivateLandFetch(TableGame.Seat seat, GoldfishPlayer.Permanent source)
    {
        if (!CanActivateAtDecision(seat))
        {
            return false;
        }
        return AdvanceRoot(() =>
        {
            int id = _stack.Commit(seat.Position, new Item(source.Id, Source: source, Ability: ModelAbility.LandFetch));
            if (id != 0)
            {
                seat.Player.PayLandFetch(source);
            }
            return id;
        });
    }

    internal bool ActivatePaidEffect(TableGame.Seat seat, Permanent source, Effect effect, Cost cost, Cost? reserve)
    {
        if (!CanActivateAtDecision(seat)
            || !seat.Player.PayActivatedEffect(source, effect, cost, reserve, spend: false))
        {
            return false;
        }

        return AdvanceRoot(() =>
        {
            int id = _stack.Commit(seat.Position, new Item(source.Id, Source: source, Effect: effect));
            if (id == 0)
            {
                return 0;
            }
            if (!seat.Player.PayActivatedEffect(source, effect, cost, reserve, spend: true))
            {
                throw new InvalidOperationException("A preflighted activation payment became unavailable.");
            }
            if (effect.ActivationTaps && effect.Kind == EffectKind.OpponentLifeLoss
                && seat.Player.CanDrawFromLifeGain(effect.DrainLifeGain))
            {
                // Activate mana abilities while holding priority, before anyone can respond to the drain.
                seat.Player.Mana.PrepareDescendDraw(reserve);
            }
            return id;
        });
    }

    internal void ActivateDoom(TableGame.Seat seat, Permanent doom)
    {
        AdvanceRoot(() =>
        {
            int frame = _stack.Commit(seat.Position, new Item(doom.Id, Source: doom, Ability: ModelAbility.DoctorDoom));
            if (frame != 0)
            {
                seat.Player.Tap(doom);
            }
            return frame;
        });
    }

    // Cleanup only gives priority if discarding produces work. Then repeat cleanup after it resolves.
    internal void Cleanup(TableGame.Seat active)
    {
        while (!_game.Finished && active.Loss is null)
        {
            _advancing = true;
            try
            {
                _root = 0;
                active.Player.DiscardExcessCards();
                if (!_stack.HasPending && !_stack.Stopped)
                {
                    return;
                }
                PassPriority(TurnStep.Cleanup);
                // Priority during cleanup creates another cleanup step, including a new expiry.
                foreach (var seat in _game.Seats)
                {
                    seat.Player.ExpireCleanupGrants();
                }
            }
            finally
            {
                _advancing = false;
            }
        }
    }

    // Settle events from land plays and model actions before the next main-phase decision.
    internal void FinishModelAction()
    {
        if (!UseCardModels || _advancing || _game.Finished)
        {
            return;
        }
        _advancing = true;
        try
        {
            _root = 0;
            Exit = _stack.AdvanceToEmptyStackDecision(0);
            if (Exit == StackExit.Stopped)
            {
                _game.StopStackPilot();
            }
        }
        finally
        {
            _advancing = false;
        }

        if (Exit == StackExit.Decision && _game.Seats[_active].MainPhase)
        {
            _game.Seats[_active].Player.ActivateFetchLands();
        }
    }

    // Policy or the combo planner already paid. Keep the chosen mode, X and protection on this spell.
    internal bool CastModel(TableGame.Seat seat, int cardId, GoldfishCard spell, bool free = false,
        TableRemoval.Target target = default, int counters = 0, bool fromTop = false,
        Permanent? historicPermission = null, Cost? remaining = null, int[]? unavailable = null, bool wins = false,
        GoldfishPlayer.GraveyardCastCost? graveyardCost = null, Permanent? modeTarget = null,
        GoldfishPlayer.GraveyardTarget? reanimation = null, int? selectedX = null, Permanent? ritualVictim = null)
    {
        if (seat.Player.CannotCastSpells || (historicPermission is not null && (!fromTop || seat.Player.HistoricTopSource(cardId) != historicPermission))
            || !seat.Player.PrepareReanimation(spell, ref reanimation))
        {
            return false;
        }
        if (target.IsModal && (target.Caster != seat || target.Removal.ModalSource?.SpellMode != spell.SpellMode || !target.IsLegal))
        {
            return false;
        }
        if (spell.SpellMode is not null && !target.IsModal && (target != default || (modeTarget is null
            ? !seat.Player.TrySelectSpellTarget(spell, out modeTarget) : !seat.Player.LegalSpellChoice(spell, modeTarget))))
        {
            return false;
        }
        if (counters > 0)
        {
            spell = spell.WithCounterX(counters);
        }
        if (!seat.Player.TrySelectPlayerTarget(spell, cardId, out int? playerTarget))
        {
            return false;
        }
        spell = seat.Player.AnnounceCast(spell, free, remaining, unavailable);
        int sweepX = spell.ChosenSearchX ?? selectedX ?? seat.Player.ChooseSweepX(cardId);
        var model = new ModelSpell(spell, target, counters, wins, seat.Player.SunburstCharge(spell, free), playerTarget);

        int Publish()
        {
            int id = _stack.Commit(seat.Position, new Item(cardId, Free: free, Model: model,
                Subject: modeTarget, Amount: sweepX, GraveyardTarget: reanimation));
            if (id == 0)
            {
                return 0;
            }

            if (RecordTrace && _stack.TryGet(id, out var frame))
            {
                _trace.Add($"Commit {id} parent={frame.CauseId} seat={seat.Position} card={cardId} target=0");
            }

            if (fromTop)
            {
                seat.Player.TakeTopForPlay(historicPermission);
            }
            seat.Player.TakeFromOrigin(cardId, remaining, unavailable, graveyardCost, modeTarget, sweepX, reanimation, playerTarget,
                ritualVictim, interaction: target, announced: spell, free: free);
            return id;
        }

        // A spell cast during resolution waits until its parent finishes before anyone gets priority.
        return _advancing ? Publish() != 0 : AdvanceRoot(Publish);
    }

    // Model a board-only combo as a single activation. Its caller checks all pieces again after priority.
    internal bool ComboWindow(TableGame.Seat seat, List<Permanent> pieces)
    {
        if (pieces.Count == 0 || _advancing)
        {
            return false;
        }
        var source = pieces[0];
        return AdvanceRoot(() => _stack.Commit(seat.Position, new Item(source.Id, Source: source, Ability: ModelAbility.BoardCombo)));
    }
}
