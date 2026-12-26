namespace DeckFlow.Core.Goldfish;

internal sealed class TableRecordedGames
{
    private const int CardsPerSeat = PodRules.HandSize + TableGame.EarlyDrawCount;
    internal const int RowSize = 1 + TableSimulator.SeatCount * CardsPerSeat;

    private readonly byte[][] _chunks;

    internal TableRecordedGames(byte[][] chunks)
    {
        _chunks = chunks;
        Count = chunks.Sum(chunk => chunk.Length / RowSize);
    }

    internal int Count { get; }

    internal static TableRecordedGames Record(IReadOnlyList<GoldfishDeck> decks, bool[][] eligible, int seed,
        int firstGame, int gameCount, int workers, CancellationToken cancellationToken)
    {
        byte[][] chunks = TableGameRunner.Run(firstGame, gameCount, workers, cancellationToken, (start, count, token) =>
        {
            var rows = new byte[count * RowSize];
            var nextBySeat = new int[TableSimulator.SeatCount];
            void RecordCard(TableGame.Seat seat, int id)
            {
                if (eligible[seat.Position][id])
                {
                    rows[nextBySeat[seat.Position]++] = (byte)id;
                }
            }

            for (int row = 0; row < count; row++)
            {
                int offset = row * RowSize;
                for (int seat = 0; seat < nextBySeat.Length; seat++)
                {
                    nextBySeat[seat] = offset + 1 + seat * CardsPerSeat;
                }

                var game = new TableGame(decks, seed, start + row);
                game.Run(token, recordEarly: RecordCard);
                rows[offset] = (byte)((game.Winner?.Position ?? -1) + 1);
            }

            return rows;
        });
        return new TableRecordedGames(chunks);
    }

    internal byte[] Winners(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var winners = new byte[Count];
        int index = 0;
        foreach (byte[] chunk in _chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int offset = 0; offset < chunk.Length; offset += RowSize)
            {
                winners[index++] = chunk[offset];
            }
        }

        return winners;
    }

    internal void CountEarly(byte[] winners, int[][][] earlyByWinner, CancellationToken cancellationToken)
    {
        int index = 0;
        foreach (byte[] chunk in _chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int offset = 0; offset < chunk.Length; offset += RowSize)
            {
                int winner = winners[index++];
                for (int seat = 0; seat < TableSimulator.SeatCount; seat++)
                {
                    ReadOnlySpan<byte> cards = chunk.AsSpan(offset + 1 + seat * CardsPerSeat, CardsPerSeat);
                    foreach (byte id in cards)
                    {
                        // Why: Library card IDs start after the commanders, leaving zero for empty slots.
                        if (id == 0)
                        {
                            break;
                        }

                        earlyByWinner[seat][id][winner]++;
                    }
                }
            }
        }
    }
}
