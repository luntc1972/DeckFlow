using System.Runtime.CompilerServices;
using DeckFlow.Core.Knowledge;
using Microsoft.Data.Sqlite;

namespace DeckFlow.Core.Tests;

[CollectionDefinition(nameof(CategoryCacheSchemaFileReleaseCollection), DisableParallelization = true)]
public sealed class CategoryCacheSchemaFileReleaseCollection
{
}

[Collection(nameof(CategoryCacheSchemaFileReleaseCollection))]
public sealed class CategoryCacheSchemaFileReleaseTests
{
    [Fact]
    public async Task EnsureSchemaAsync_FreshSqliteDb_ReleasesFileWithoutFinalizers()
    {
        // The blocker may still use these after an assertion timeout or when the gate is first set.
        var entered = new ManualResetEventSlim();
        var gate = new ManualResetEventSlim();
        using var stopCollection = new CancellationTokenSource();
        Task? collectionLoop = null;
        DirectoryInfo? directory = null;

        try
        {
            QueueFinalizerBlocker(entered, gate);
            GC.Collect();
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10)), "The finalizer blocker did not start.");

            collectionLoop = Task.Run(() =>
            {
                while (!stopCollection.IsCancellationRequested)
                {
                    GC.Collect();
                    Thread.Sleep(1);
                }
            });

            directory = Directory.CreateTempSubdirectory("DeckFlow-CategoryCacheSchema-");
            var fullPath = Path.Combine(directory.FullName, "knowledge.db");
            var repository = new CategoryKnowledgeRepository(fullPath);
            await repository.GetCategoriesAsync("Any Card");

            using var poolConnection = new SqliteConnection($"Data Source={fullPath}");
            SqliteConnection.ClearPool(poolConnection);
            Assert.Null(Record.Exception(() => Directory.Delete(directory.FullName, recursive: true)));
        }
        finally
        {
            stopCollection.Cancel();
            gate.Set();
            if (collectionLoop is not null)
            {
                await collectionLoop;
            }

            if (directory is not null && Directory.Exists(directory.FullName))
            {
                try
                {
                    Directory.Delete(directory.FullName, recursive: true);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Best-effort cleanup must preserve the original failure.
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void QueueFinalizerBlocker(ManualResetEventSlim entered, ManualResetEventSlim gate)
    {
        _ = new FinalizerBlocker(entered, gate);
    }

    private sealed class FinalizerBlocker(ManualResetEventSlim entered, ManualResetEventSlim gate)
    {
        ~FinalizerBlocker()
        {
            entered.Set();
            gate.Wait();
        }
    }
}
