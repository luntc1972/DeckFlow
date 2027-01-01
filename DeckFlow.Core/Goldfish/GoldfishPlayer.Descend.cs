namespace DeckFlow.Core.Goldfish;

/// <summary>Tracks permanent cards reaching the graveyard for Starving Revenant.</summary>
internal sealed partial class GoldfishPlayer
{
    private readonly bool _tracksDescend;
    private List<int>? _graveyard;
    internal IReadOnlyList<int> Graveyard => _graveyard is null ? Array.Empty<int>() : _graveyard;
    private int _graveyardPermanents;
    private bool _shufflePending;

    internal bool HasDescendEight => _graveyardPermanents >= 8;
    internal int DescendShortfall => _tracksDescend ? Math.Max(0, 8 - _graveyardPermanents) : 0;

    /// <summary>Counts original card faces, excluding tokens and commanders sent to the command zone.</summary>
    internal void RecordGraveyardCard(int id, bool endOfBatch = true)
    {
        if (!HasManaModels && !_models.HasLandModels && !_tracksDescend && !_models.HasDoctorModels && !_models.HasSpockModels && !_models.HasRalModels && !_models.HasCounselModels)
        {
            return;
        }

        if (id >= CommanderCount)
        {
            if (_graveyard?.Contains(id) == true)
            {
                return;
            }

            (_graveyard ??= new()).Add(id);
            var card = Card(id);
            _shufflePending |= card.Name == "Ulamog, the Infinite Gyre";
            if (card.IsPermanent || card.IsLand)
            {
                _graveyardPermanents++;
            }
        }

        // Ulamog clears the entire simultaneous batch, including cards processed after it.
        if (endOfBatch && _shufflePending)
        {
            _graveyard?.Clear();
            _graveyardPermanents = 0;
            _shufflePending = false;
        }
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
        RecordGraveyardCard(permanent.Id);
        LeaveCardModels(permanent);
    }

    /// <summary>Records a single simultaneous group of deaths before resolving graveyard triggers.</summary>
    internal void PutInGraveyard(IReadOnlyList<Permanent> dying)
    {
        MoveDeathsToGraveyard(dying);
        foreach (var permanent in dying)
        {
            LeaveCardModels(permanent);
        }
    }

    /// <summary>Moves a simultaneous group of deaths before any leave models run.</summary>
    internal void MoveDeathsToGraveyard(IReadOnlyList<Permanent> dying)
    {
        for (int i = 0; i < dying.Count; i++)
        {
            RemoveFromBoard(dying[i]);
            RecordGraveyardCard(dying[i].Id, endOfBatch: i == dying.Count - 1);
        }
    }

    /// <summary>Prioritizes reaching eight and keeps a card only if the forecasted losses are survivable.</summary>
    internal void SurveilForRevenant()
    {
        int seen = Math.Min(2, _remaining);
        for (int i = 0; i < seen; i++)
        {
            RecordSlotAccess(_library[_remaining - 1 - i]);
        }

        int bury = seen;
        if (seen > 0 && Driver.Life > GoldfishCastForecast.RevenantSurveilLoss(this,
            ForecastCreatureEntries(1, token: false, additionalCasts: 0, countDraws: true)))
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
                    if ((card.IsPermanent || card.IsLand) && card.Name != "Ulamog, the Infinite Gyre")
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
