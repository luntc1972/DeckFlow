using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Dispatches card-specific events alongside the general Oracle effects.</summary>
internal sealed partial class GoldfishPlayer
{
    private readonly GoldfishDeckFacts _models;
    internal bool HasManaModels => _models.HasManaModels;
    internal bool HasPowerMana => _models.HasPowerMana && _inOwnTurn;
    internal bool HasCopyActivations => _models.HasCopyActivations;
    internal bool HasChargeMana => _models.HasChargeMana;
    private int _modelDraws;
    private int _lastModelDrawTurn = -1;
    private int _modelLifeGained;
    private int _lastLifeGainTurn = -1;
    private bool _dispatchingDraw;
    private Queue<(int Count, OpponentReactions? Reactions)>? _nestedDraws;

    /// <summary>Describes specialized behavior separately from text recognized by the line parser.</summary>
    internal static string? ModelFor(string name) => CounselModel(name);

    /// <summary>Visits opponents still in the game, using seat order for deterministic choices.</summary>
    private IEnumerable<TableGame.Seat> LiveRivals()
    {
        if (Driver is TableGame.Seat self)
        {
            foreach (var rival in self.Game.Seats)
            {
                if (rival != self && rival.Loss is null)
                {
                    yield return rival;
                }
            }
        }
    }

    /// <summary>Processes upkeep triggers before the draw step.</summary>
    private void StartCardModels()
    {
        if (_models.HasCounselModels)
        {
            UpkeepCounsel();
        }
    }

    /// <summary>Gets total life gained in the current turn.</summary>
    internal int LifeGainedThisTurn => _lastLifeGainTurn == Driver.Turn ? _modelLifeGained : 0;

    /// <summary>Records life gained this turn separately from the net life change.</summary>
    internal void RecordModelLifeGain(int amount)
    {
        if (_lastLifeGainTurn != Driver.Turn)
        {
            _lastLifeGainTurn = Driver.Turn;
            _modelLifeGained = 0;
        }
        _modelLifeGained += amount;
    }

    /// <summary>Processes the end step before temporary effects expire.</summary>
    private void EndCardModels()
    {
        if (_models.HasCounselModels)
        {
            EndCounsel();
        }
    }

    /// <summary>Tracks actual non-opening draws, including crossing the second draw in a batch.</summary>
    internal OpponentReactions? CaptureDrawModels(int count)
    {
        if (_lastModelDrawTurn != Driver.Turn)
        {
            _lastModelDrawTurn = Driver.Turn;
            _modelDraws = 0;
        }
        bool second = _modelDraws < 2 && _modelDraws + count >= 2;
        _modelDraws += count;
        // Reserve the entire table's reactions before a listener can cause more draws.
        return second ? CaptureRivalReactions(GoldfishRuleEvent.OpponentDrawsSecondCard) : null;
    }

    internal void DrawCardModels(int count, OpponentReactions? reactions)
    {
        if (_dispatchingDraw)
        {
            (_nestedDraws ??= new()).Enqueue((count, reactions));
            return;
        }

        _dispatchingDraw = true;
        try
        {
            do
            {
                if (reactions is not null && Driver is TableGame.Seat self)
                {
                    foreach (var rival in self.Game.Seats)
                    {
                        if (rival != self && rival.Loss is null)
                        {
                            reactions.Resolve(rival.Player);
                        }
                    }
                }
                if (_nestedDraws is null || !_nestedDraws.TryDequeue(out var next))
                {
                    break;
                }
                // Nested cards already drawn belong to the remaining observers even if the drawer lost.
                (count, reactions) = next;
            } while (Driver is TableGame.Seat seat ? !seat.Game.Finished : !Driver.Finished);
        }
        finally
        {
            _dispatchingDraw = false;
        }
    }

    /// <summary>Processes spell-cast triggers after payment, including reactions from other players.</summary>
    private void CastCardModels(int id, Cost? pending, ReadOnlySpan<int> unavailable, Permanent? modeTarget, int sweepX,
        GraveyardTarget? reanimation, int? playerTarget, int priorCasts, TableRemoval.Target interaction, GoldfishCard? announced)
    {
        var loyalty = _models.HasCastRules ? TriggerCastRules(Card(id), opponent: false) : null;
        if (_models.HasRalModels)
        {
            CastRal(id, loyalty, modeTarget, sweepX, reanimation, playerTarget, priorCasts, interaction, announced);
        }
        else if (_models.HasMagecraftRules && Card(id).IsInstantOrSorcerySpell)
        {
            // With Ral models present, CastRal dispatches both the cast and each spell copy.
            TriggerMagecraft();
        }
        if (_models.HasOwnSecondSpellEvents && SpellsCastThisTurn == 2)
        {
            QueueTrigger(Trigger.OwnSecondSpell, instantOrSorcery: Card(id).IsInstantOrSorcerySpell);
        }
        if (_models.HasSecondSpellEvents && SpellsCastThisTurn == 2)
        {
            QueueTrigger(Trigger.PlayerSecondSpell, instantOrSorcery: Card(id).IsInstantOrSorcerySpell);
        }
        if (Driver is not TableGame.Seat self)
        {
            return;
        }

        foreach (var seat in self.Game.Seats)
        {
            if (seat == self || seat.Loss is not null)
            {
                continue;
            }
            var other = seat.Player;
            if (other._models.HasRivalCastRules)
            {
                other.TriggerCastRules(Card(id), opponent: true);
            }
            if (other._models.HasSecondSpellEvents && SpellsCastThisTurn == 2)
            {
                other.QueueTrigger(Trigger.PlayerSecondSpell);
            }
            if (other._models.HasCounselModels || other._models.HasOpponentCastRules)
            {
                other.OpponentCastCounsel(self, Card(id), pending, unavailable);
            }
        }

        // Existing listeners must see the cast before an inline flash response can
        // introduce a new listener. The stack pilot owns its own priority windows.
        if (self.Game.StackPilot is null)
        {
            foreach (var seat in self.Game.Seats)
            {
                if (self.Loss is not null || self.Game.Finished)
                {
                    break;
                }
                if (seat != self && seat.Loss is null && seat.Player._models.HasFlashGrants)
                {
                    seat.Player.TryFlashPermanent();
                }
            }
        }
    }

    /// <summary>Processes one battlefield entry, including land plays.</summary>
    private void EnterCardModels(Permanent permanent)
    {
        if (permanent.Card.Saga is { } saga)
        {
            StartSaga(permanent, saga);
        }
        ApplyEntryReplacements(permanent);
        if (permanent.Land && _models.HasLandModels)
        {
            EnterLandModel(permanent);
        }
        if (_models.HasVanishing)
        {
            foreach (var effect in permanent.Card.Effects)
            {
                if (effect.Kind == EffectKind.RemoveTimeCounter)
                {
                    permanent.TimeCounters += CounterAmount(permanent.Card, effect.Amount);
                    RecordCounterPlacement(permanent, effect.Amount);
                }
            }
        }
        if (!permanent.Creature && !permanent.Land && permanent.Card.Rules.Count > 0)
        {
            TriggerEntryRules(permanent);
        }
    }

    // Tapped entry changes the permanent before any player responds to the entry.
    private void ApplyEntryReplacements(Permanent entering)
    {
        CardType types = (entering.Creature ? CardType.Creature : CardType.None)
            | (entering.Artifact ? CardType.Artifact : CardType.None);
        entering.Tapped = entering.Tapped || OpponentsTapEntering(types);
    }

    private bool OpponentsTapEntering(CardType types)
    {
        if (types == CardType.None || Driver is not TableGame.Seat self || !self.Game.HasEntryReplacements)
        {
            return false;
        }

        foreach (var seat in self.Game.Seats)
        {
            if (seat == self || seat.Loss is not null || !seat.Player._models.HasEntryReplacements)
            {
                continue;
            }

            foreach (var source in seat.Player.Board)
            {
                if (!source.Removed && !source.Land && (((types & CardType.Creature) != 0 && source.Card.TapsOpposingCreatures)
                    || source.Card.Effects.Any(effect => effect.Kind == EffectKind.OpposingEntryTapped
                        && (effect.AffectedTypes & types) != 0)))
                {
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>Records specialized death events after all cards in the batch have moved.</summary>
    private void LeaveCardModels(Permanent permanent)
    {
        if (_models.HasSelfDeathTriggers)
        {
            FireSourceEvent(permanent, Trigger.SelfDies);
        }
        if (permanent.ReturnTappedTurn == Driver.Turn && permanent.Creature && permanent.Id >= CommanderCount
            && Graveyard.Contains(permanent.Id))
        {
            var target = CurrentGraveyardTarget(permanent.Id);
            for (int i = 0; i < permanent.ReturnTappedCount; i++)
            {
                _triggers!.EnqueueDeathReturn(this, permanent, target);
            }
        }
        if (_models.HasDeathReturn && permanent.Creature && permanent.Id >= CommanderCount)
        {
            QueueDeathReturn(permanent);
        }
    }

    /// <summary>Applies supplemental resolution effects before recording spent spells.</summary>
    private void ResolveCardModels(int id, Permanent? source, Permanent? modeTarget, bool removalMode, GoldfishCard? announced)
    {
        if (source is null)
        {
            if (!removalMode)
            {
                ResolveSpellMode(announced ?? Card(id), modeTarget);
            }
            ResolveSpellRules(Card(id));
        }
        if (HasManaModels)
        {
            ResolveManaModel(id);
        }
        if (_models.HasCounselModels)
        {
            ResolveCounsel(id, source);
        }
        if (source is null && Card(id).IsInstantOrSorcerySpell && !ExileOnStackExit(id) && !Card(id).ExileOnResolution)
        {
            RecordGraveyardCard(id);
        }
    }

    /// <summary>Runs activated abilities with the remaining main-phase resources.</summary>
    internal void ActivateCardModels()
    {
        if (_models.HasLandModels)
        {
            ActivateLandModels();
        }
        if (_models.TransmuteSources.Count > 0)
        {
            ActivateTransmute();
        }
        if (_models.HasTapForEvasion && !AfterCombat)
        {
            foreach (var source in Board.Where(piece => !piece.Tapped && !piece.Removed).ToArray())
            {
                foreach (var effect in source.Card.Effects)
                {
                    if (effect.TargetedTap is { } ability && source.IsActive(effect))
                    {
                        OfferLandActivation(source, ability);
                    }
                }
            }
        }
        if (_models.HasGraveyardReturnCost)
        {
            CastByReturningCreature();
        }
        if (_models.HasGraveyardCasting)
        {
            CastFromGraveyard();
        }
        if (_models.HasLevels)
        {
            ActivateLevels();
        }
        if (_models.HasRalModels)
        {
            ActivateRal();
        }
        if (_models.HasCounselModels)
        {
            ActivateCounsel();
        }
    }
}
