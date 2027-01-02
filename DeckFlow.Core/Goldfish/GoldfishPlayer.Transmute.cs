namespace DeckFlow.Core.Goldfish;

/// <summary>Uses Transmute from hand with spare main-phase mana.</summary>
internal sealed partial class GoldfishPlayer
{
    private int _transmuteTurn = -1;

    private void ActivateTransmute()
    {
        if (_transmuteTurn == Driver.Turn || Driver.Finished)
        {
            return;
        }

        _transmuteTurn = Driver.Turn;
        foreach (string name in _models.TransmuteSources)
        {
            // Earlier searches and discard triggers can change the hand.
            for (int i = 0; i < Hand.Count; i++)
            {
                int id = Hand[i];
                var source = Card(id);
                if (source.Name == name && source.TransmuteCost is { } cost)
                {
                    Transmute(id, source.ManaValue, cost);
                    if (Driver.Finished)
                    {
                        return;
                    }

                    break;
                }
            }
        }
    }

    private void Transmute(int id, double manaValue, GoldfishCard.Cost cost)
    {
        int target = ChooseHighestValueCard(Library.ToArray(), card => card.ManaValue == manaValue);
        if (target < 0 || !Mana.Pay(cost, reserve: Policy.TableReserve(excluded: id)))
        {
            return;
        }

        DiscardCard(id);
        if (Driver.Finished)
        {
            return;
        }

        var search = CaptureLibrarySearch();
        // A discard listener may have drawn the chosen card or moved it to another slot.
        int slot = Library.IndexOf(target);
        if (slot >= 0)
        {
            SetAside(slot);
            PutIntoHand(target);
        }

        Shuffle();
        search?.Resolve();
    }
}
