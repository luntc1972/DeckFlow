namespace DeckFlow.Core.Goldfish;

/// <summary>Routes table discard effects and the abilities they trigger.</summary>
internal sealed partial class TableGame
{
    /// <summary>Queues each eligible seat's discard listeners for a completed discard.</summary>
    private void QueueTableDiscards(Seat discarder, int count)
    {
        foreach (int position in Order)
        {
            Seat listener = Seats[position];
            if (listener.Loss is null)
            {
                listener.Player.QueueDiscardTriggers(count, own: listener == discarder);
            }
        }
    }

    /// <summary>Makes each living opposing seat discard the requested number of cards.</summary>
    private void DiscardFromOpponents(Seat caster, int count)
    {
        Span<int> discarded = stackalloc int[TableSimulator.SeatCount];
        discarded.Clear();
        foreach (int position in Order)
        {
            Seat opponent = Seats[position];
            if (opponent != caster && opponent.Loss is null)
            {
                discarded[position] = opponent.Player.RemoveDiscardedCards(count);
            }
        }

        // All affected hands change before any discard trigger is processed.
        foreach (int position in Order)
        {
            if (discarded[position] > 0)
            {
                QueueTableDiscards(Seats[position], discarded[position]);
            }
        }
    }
}
