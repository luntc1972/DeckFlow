using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Tracks permanent cards reaching the graveyard for descend abilities.</summary>
internal sealed partial class GoldfishPlayer
{
    private readonly bool _tracksDescend;
    private List<int>? _graveyard;
    private int[]? _graveyardVersions;

    // A card that returns to the graveyard before resolution is a new object, even in the same deck slot.
    internal sealed record GraveyardTarget(int CardId, int Version);

    private GraveyardTarget? ChooseGraveyardTarget(Func<GoldfishCard, bool> eligible)
    {
        int id = ChooseHighestValueCard(Graveyard, eligible);
        if (id < 0)
        {
            return null;
        }
        return CurrentGraveyardTarget(id);
    }

    private GraveyardTarget CurrentGraveyardTarget(int id)
    {
        _graveyardVersions ??= new int[_cards.Count];
        return new(id, _graveyardVersions[id]);
    }

    private bool IsCurrentGraveyardTarget(GraveyardTarget target) =>
        Graveyard.Contains(target.CardId) && _graveyardVersions?[target.CardId] == target.Version;

    private static bool MatchesRecoveryTarget(GoldfishCard card, RecoveryFilter filter) => filter switch
    {
        RecoveryFilter.Historic => card.IsHistoric,
        RecoveryFilter.Artifact => (card.Types & CardType.Artifact) != 0,
        RecoveryFilter.Creature => card.IsCreature,
        _ => false,
    };

    /// <summary>Choose the graveyard object before paying the activation cost.</summary>
    internal bool TryActivateRecovery(Permanent source, Effect effect)
    {
        if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } stack } controller
            && (!stack.PrepareActivation(controller) || Policy.PassOnOptionalActions))
        {
            return false;
        }
        var target = ChooseRecoveryTarget(effect);
        if (target is null || Driver.Finished || source.Removed || !Board.Contains(source)
            || !source.IsActive(effect) || !source.Card.Effects.Contains(effect))
        {
            return false;
        }
        if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } pilot } seat)
        {
            return pilot.ActivateRecovery(seat, source, effect, target);
        }
        if (!TrySacrificeFoods(effect.ActivationFoodCost, spend: true))
        {
            return false;
        }
        if (!Driver.Finished)
        {
            ResolveRecovery(effect, target);
        }
        return true;
    }

    internal GraveyardTarget? ChooseRecoveryTarget(Effect effect) =>
        ChooseGraveyardTarget(card => CanRecover(card, effect));

    private static bool CanRecover(GoldfishCard card, Effect effect) =>
        MatchesRecoveryTarget(card, effect.RecoveryTarget)
        && (effect.MaximumTargetManaValue == 0 || card.ManaValue <= effect.MaximumTargetManaValue);

    /// <summary>Returning the same card slot to the graveyard does not restore the old target.</summary>
    internal bool ResolveRecovery(Effect effect, GraveyardTarget target)
    {
        if (!IsCurrentGraveyardTarget(target) || !CanRecover(Card(target.CardId), effect)
            || !TakeFromGraveyard(target.CardId))
        {
            return false;
        }
        if (effect.Kind == EffectKind.GraveyardToBattlefield)
        {
            Resolve(target.CardId);
        }
        else
        {
            Hand.Add(target.CardId);
        }
        return true;
    }

    internal IReadOnlyList<int> Graveyard => _graveyard is null ? Array.Empty<int>() : _graveyard;
    private int _graveyardPermanents;
    private int _pendingGraveyardShuffles;

    internal bool HasDescend(int threshold) => _graveyardPermanents >= threshold;
    // Discard and land choices can prepare a later payoff. Mana discards require a live one.
    internal int DescendShortfall => LiveDescendShortfall(includeMet: false) ?? _models.DeckDescendShortfall(_graveyardPermanents);
    internal int NextDescendShortfall() => LiveDescendShortfall(includeMet: false) ?? 0;

    private int? LiveDescendShortfall(bool includeMet)
    {
        if (!_tracksDescend)
        {
            return null;
        }

        int? needed = null;
        foreach (var piece in Board)
        {
            if (piece.Removed)
            {
                continue;
            }
            foreach (var effect in piece.Card.Effects)
            {
                if (effect.MinimumGraveyardPermanents <= 0 || !piece.IsActive(effect))
                {
                    continue;
                }
                int missing = effect.MinimumGraveyardPermanents - _graveyardPermanents;
                if (missing <= 0 && includeMet)
                {
                    return 0;
                }
                if (missing > 0 && (needed is null || missing < needed))
                {
                    needed = missing;
                }
            }
        }
        return needed;
    }

    internal bool CanDrawFromLifeGain(int amount) =>
        Board.Exists(piece => !piece.Removed
            && piece.Card.Effects.Any(effect => effect.Kind == GoldfishCard.EffectKind.DrawWithGainedLife
                && effect.Trigger == GoldfishCard.Trigger.LifeGained && piece.IsActive(effect)))
        && CanPayForLifeDraw(amount, amount, prospectiveGain: amount);

    private bool TracksGraveyard => _models.HasCounterTransform || _models.HasReanimation || _models.HasGraveyardCasting || _models.HasMilledCardPermission
        || _models.HasDeathReturn || _models.HasGraveyardShuffle || _models.HasGraveyardRecovery || _models.HasActivatedSacrifice
        || HasManaModels || HasCounterDamage || _models.HasLandModels || _tracksDescend
        || _models.TransmuteSources.Count > 0 || _models.HasGraveyardReturnCost
        || _models.HasRalModels || _models.HasCounselModels || _models.HasHandExchange || _models.HasVariableSweeps || Driver is TableGame.Seat { Game.StackPilot: not null };

    /// <summary>Commanders can trigger the move before the command-zone choice, but never stay in this graveyard.</summary>
    internal void RecordGraveyardCard(int id, bool endOfBatch = true)
    {
        if (!TracksGraveyard)
        {
            return;
        }

        if (id >= 0 && _graveyard?.Contains(id) != true)
        {
            var card = Card(id);
            if (id >= CommanderCount)
            {
                (_graveyard ??= new()).Add(id);
                if (_graveyardVersions is not null)
                {
                    _graveyardVersions[id]++;
                }
                if (card.IsPermanent || card.IsLand)
                {
                    _graveyardPermanents++;
                }
            }
            if (_models.HasGraveyardShuffle && card.ShufflesGraveyard)
            {
                if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } pilot })
                {
                    pilot.CaptureGraveyardShuffle(this, id, card.Effects.First(e => e.Kind == EffectKind.ShuffleGraveyard));
                }
                else
                {
                    _pendingGraveyardShuffles++;
                }
            }
        }

        if (endOfBatch)
        {
            FinishGraveyardBatch();
        }
    }

    private void FinishGraveyardBatch()
    {
        // The legacy policy returns eligible creatures before shuffling the remaining cards.
        // The pilot captured each occurrence separately and allows responses.
        while (_pendingGraveyardShuffles > 0)
        {
            _pendingGraveyardShuffles--;
            ShuffleGraveyard();
        }
    }

    internal void ShuffleGraveyard()
    {
        if (_graveyard is { } cards)
        {
            foreach (int id in cards)
            {
                if (!Library.Contains(id) && !Hand.Contains(id) && !Board.Exists(piece => piece.Id == id))
                {
                    PutOnTop(id);
                }
            }
            cards.Clear();
        }
        _graveyardPermanents = 0;
        Shuffle();
    }

    /// <summary>Removes the original card before returning it to another zone.</summary>
    internal bool TakeFromGraveyard(int id)
    {
        if (_graveyard?.Remove(id) != true)
        {
            return false;
        }

        if (Card(id).IsPermanent || Card(id).IsLand)
        {
            _graveyardPermanents--;
        }

        return true;
    }

    /// <summary>Moves a destroyed or sacrificed permanent off the battlefield and records its original card.</summary>
    internal void PutInGraveyard(Permanent permanent)
    {
        using var deaths = _models.HasSelfDeathTriggers || _models.HasGrantedDeathReturn
            ? _triggers?.DeferUntilRuleCompletes() : null;
        RemoveFromBoard(permanent);
        RecordGraveyardCard(permanent.Id, endOfBatch: false);
        LeaveCardModels(permanent);
        FinishGraveyardBatch();
    }

    /// <summary>Records a single simultaneous group of deaths before resolving graveyard triggers.</summary>
    internal void PutInGraveyard(IReadOnlyList<Permanent> dying)
    {
        using var deaths = _models.HasSelfDeathTriggers || _models.HasGrantedDeathReturn
            ? _triggers?.DeferUntilRuleCompletes() : null;
        DetachDepartingPairs(dying);
        for (int i = 0; i < dying.Count; i++)
        {
            RemoveFromBoard(dying[i]);
            RecordGraveyardCard(dying[i].Id, endOfBatch: false);
        }
        foreach (var permanent in dying)
        {
            LeaveCardModels(permanent);
        }
        FinishGraveyardBatch();
    }

    /// <summary>Prioritizes descend, keeping one card to start a draw chain if the life loss is safe.</summary>
    internal void SurveilThenDraw(int count, int lifeLoss)
    {
        int seen = Math.Min(count, _remaining);
        // A live drain already rewards a draw, even if another drain needs more permanents.
        int needed = LiveDescendShortfall(includeMet: true) ?? _models.DeckDescendShortfall(_graveyardPermanents);
        int permanents = 0;
        int reshuffler = -1;
        int other = -1;
        for (int i = _remaining - 1; i >= _remaining - seen; i--)
        {
            RecordSlotAccess(_library[i]);
            var card = Card(_library[i]);
            if (card.ShufflesGraveyard)
            {
                reshuffler = i;
            }
            else if (card.CanRemainForDescend)
            {
                permanents++;
            }
            else
            {
                other = i;
            }
        }

        bool keep = (reshuffler >= 0 || (seen > needed && permanents >= needed))
            && CanPayForLifeDraw(1, lifeLoss, milling: seen - 1);
        // Milling a reshuffler also loses the permanent cards already in the graveyard.
        int preferred = reshuffler >= 0 ? reshuffler : needed > 0 ? other : -1;
        if (keep && preferred >= 0)
        {
            SwapLibraryCards(preferred, _remaining - seen);
        }
        MillFromTop(keep ? seen - 1 : seen);
        if (keep)
        {
            Draw(1, lifeLoss: lifeLoss);
        }
    }
}
