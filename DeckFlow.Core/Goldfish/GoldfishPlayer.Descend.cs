using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Tracks permanent cards reaching the graveyard for Starving Revenant.</summary>
internal sealed partial class GoldfishPlayer
{
    private readonly bool _tracksDescend;
    private List<int>? _graveyard;
    private int[]? _graveyardVersions;

    // A card that returns to the graveyard before resolution is a new object, even in the same deck slot.
    internal sealed record GraveyardTarget(int CardId, int Version);

    private GraveyardTarget? ChooseGraveyardTarget(Func<GoldfishCard, bool> eligible)
    {
        int id = DoctorChoice(Graveyard, eligible);
        if (id < 0)
        {
            return null;
        }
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
        var target = ChooseGraveyardTarget(card => MatchesRecoveryTarget(card, effect.RecoveryTarget));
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

    /// <summary>Returning the same card slot to the graveyard does not restore the old target.</summary>
    internal bool ResolveRecovery(Effect effect, GraveyardTarget target)
    {
        if (!IsCurrentGraveyardTarget(target) || !MatchesRecoveryTarget(Card(target.CardId), effect.RecoveryTarget)
            || !TakeFromGraveyard(target.CardId))
        {
            return false;
        }
        Hand.Add(target.CardId);
        return true;
    }

    internal IReadOnlyList<int> Graveyard => _graveyard is null ? Array.Empty<int>() : _graveyard;
    private int _graveyardPermanents;
    private int _pendingGraveyardShuffles;

    internal bool HasDescendEight => _graveyardPermanents >= 8;
    internal int DescendShortfall => _tracksDescend ? Math.Max(0, 8 - _graveyardPermanents) : 0;

    private bool TracksGraveyard => _models.HasGraveyardShuffle || _models.HasGraveyardRecovery || HasManaModels || _models.HasLandModels || _tracksDescend
        || _models.TransmuteSources.Count > 0 || _models.HasDoctorModels || _models.HasSpockModels
        || _models.HasRalModels || _models.HasCounselModels || Driver is TableGame.Seat { Game.StackPilot: not null };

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
        RemoveFromBoard(permanent);
        RecordGraveyardCard(permanent.Id, endOfBatch: false);
        LeaveCardModels(permanent);
        FinishGraveyardBatch();
    }

    /// <summary>Records a single simultaneous group of deaths before resolving graveyard triggers.</summary>
    internal void PutInGraveyard(IReadOnlyList<Permanent> dying)
    {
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

    /// <summary>Prioritizes reaching eight, then keeps one card to start the drain if the life payment is safe.</summary>
    internal void SurveilForRevenant()
    {
        int seen = Math.Min(2, _remaining);
        for (int i = 0; i < seen; i++)
        {
            RecordSlotAccess(_library[_remaining - 1 - i]);
        }

        int bury = seen;
        if (seen > 0 && Driver.Life > 3)
        {
            if (HasDescendEight)
            {
                bury--;
            }
            else if (seen == 2 && _graveyardPermanents == 7)
            {
                for (int i = _remaining - 1; i >= _remaining - 2; i--)
                {
                    var card = Card(_library[i]);
                    if (card.CanRemainForDescend)
                    {
                        SwapLibraryCards(i, _remaining - 1);
                        bury = 1;
                        break;
                    }
                }
            }
        }

        MillFromTop(bury);
        if (bury < seen)
        {
            Draw(1, lifeLoss: 3);
        }
    }
}
