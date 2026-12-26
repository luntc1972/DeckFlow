namespace DeckFlow.Core.Goldfish;

internal static class TableGameRunner
{
    private const int ChunkSize = 256;

    internal static T[] Run<T>(int firstGame, int gameCount, int workers, CancellationToken cancellationToken,
        Func<int, int, CancellationToken, T> runChunk)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(firstGame);
        ArgumentOutOfRangeException.ThrowIfNegative(gameCount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(workers);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(gameCount, int.MaxValue - firstGame);
        cancellationToken.ThrowIfCancellationRequested();

        int chunkCount = (int)((gameCount + (long)ChunkSize - 1) / ChunkSize);
        var chunks = new T[chunkCount];
        Parallel.For(0, chunkCount, new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = workers,
        }, chunk =>
        {
            int offset = chunk * ChunkSize;
            chunks[chunk] = runChunk(firstGame + offset, Math.Min(ChunkSize, gameCount - offset), cancellationToken);
        });
        return chunks;
    }
}
