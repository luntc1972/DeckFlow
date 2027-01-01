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

    /// <summary>Choose before any hands change, discard together, then draw in turn order.</summary>
    internal void ExchangeHands(Seat caster, int count, int damage)
    {
        Span<bool> accepted = stackalloc bool[TableSimulator.SeatCount];
        int active = Array.IndexOf(Order, _active?.Position ?? caster.Position);
        for (int offset = 0; offset < accepted.Length; offset++)
        {
            var seat = SeatAtOffset(active, offset);
            accepted[offset] = seat.Loss is null && seat.Player.WantsHandExchange(seat.Player.Hand.Count, count)
                && (damage == 0 || seat == caster || seat.ProtectedUntilUntap || seat.Life > damage);
        }
        Span<int> discarded = stackalloc int[TableSimulator.SeatCount];
        for (int offset = 0; offset < accepted.Length; offset++)
        {
            var player = SeatAtOffset(active, offset).Player;
            discarded[offset] = accepted[offset] ? player.RemoveDiscardedCards(player.Hand.Count) : 0;
        }
        // Legacy triggers resolve FIFO. Queue each controller's batch in reverse turn order.
        for (int offset = accepted.Length - 1; offset >= 0; offset--)
        {
            var listener = SeatAtOffset(active, offset);
            if (listener.Loss is not null)
            {
                continue;
            }
            for (int subject = 0; subject < accepted.Length; subject++)
            {
                if (discarded[subject] > 0)
                {
                    listener.Player.QueueDiscardTriggers(discarded[subject], own: offset == subject);
                }
            }
        }

        // Direct draw reactions in the legacy simulator bypass the trigger queue.
        Span<int> drawn = stackalloc int[TableSimulator.SeatCount];
        GoldfishPlayer.OpponentReactions?[]? reactions = null;
        for (int offset = 0; offset < accepted.Length; offset++)
        {
            var player = SeatAtOffset(active, offset).Player;
            drawn[offset] = accepted[offset] ? player.DrawBatch(count, opening: false) : 0;
            if (drawn[offset] > 0 && player.CaptureDrawModels(drawn[offset]) is { } pending)
            {
                (reactions ??= new GoldfishPlayer.OpponentReactions?[accepted.Length])[offset] = pending;
            }
        }
        if (damage > 0)
        {
            // The offer is not targeted. An accepted empty hand also counts as discarding the hand.
            Span<LifeChange> losses = stackalloc LifeChange[TableSimulator.SeatCount - 1];
            int n = 0;
            for (int offset = 0; offset < accepted.Length; offset++)
            {
                var opponent = SeatAtOffset(active, offset);
                if (accepted[offset] && opponent != caster)
                {
                    losses[n++] = new LifeChange(opponent.Position, -damage, caster.Position, TableLossCause.Drain);
                }
            }
            if (n > 0)
            {
                ChangeLife(losses[..n]);
            }
        }
        for (int offset = 0; offset < accepted.Length; offset++)
        {
            if (drawn[offset] > 0)
            {
                SeatAtOffset(active, offset).Player.DrawCardModels(drawn[offset], reactions?[offset]);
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
