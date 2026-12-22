using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Checks concurrent committed-state reads and writes on Windows NTFS.</summary>
public sealed class AgentRunStoreReaderConcurrencyTests
{
    /// <summary>
    /// Switching ReadSharedBytes to FileShare.Read makes the writer fail with RunLocked (research spike S1 mode A).
    /// A torn or mixed read would match no recorded generation.
    /// </summary>
    [WindowsNtfsFact]
    public void ConcurrentReads_DuringStoreCommits_WriterNeverRunLocked()
    {
        const int generationCount = 200;
        const int interiorGeneration = 100;
        var t0 = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        var root = Directory.CreateTempSubdirectory("deckflow-reader-concurrency-");
        try
        {
            using var start = new Barrier(3);
            using var observedInterior = new ManualResetEventSlim();
            using var finished = new ManualResetEventSlim();
            var runId = Guid.NewGuid();
            var probe = new Probe();
            var clock = new SettableClock();
            var store = new AgentRunStore(root.FullName, probe, clock, retryCount: 0);
            var committed = new AgentRunState[generationCount];
            var reads = new[] { new List<AgentRunState>(), new List<AgentRunState>() };
            var errors = new Exception?[3];
            var writer = StartThread(0, () =>
            {
                try
                {
                    var state = new AgentRunState
                    {
                        RunId = runId,
                        RunSpec = new AgentRunSpec { RunId = runId, InitialDeckHash = "initial-deck" },
                        CurrentRevisionId = Guid.NewGuid()
                    };
                    for (var generation = 1; generation <= generationCount; generation++)
                    {
                        clock.UtcNow = t0.AddSeconds(generation);
                        var save = store.Save(state with { CurrentRevisionId = Guid.NewGuid() });
                        Assert.True(save.Error is null, $"Generation {generation} failed to commit with {save.Error}.");
                        committed[generation - 1] = Assert.IsType<AgentRunState>(save.Value);
                        if (generation == interiorGeneration)
                        {
                            Assert.True(observedInterior.Wait(TimeSpan.FromSeconds(10)),
                                "No reader observed interior generation 100.");
                        }
                    }
                }
                finally
                {
                    finished.Set();
                }
            });

            var readers = reads.Select((observations, index) => StartThread(index + 1, () =>
            {
                var reader = new AgentRunStoreReader(root.FullName, probe, TimeProvider.System, retryDelay: TimeSpan.Zero);
                while (!finished.IsSet)
                {
                    var read = reader.ReadRun(runId);
                    if (read.Status == AgentRunReadStatus.Ok)
                    {
                        var state = Assert.IsType<AgentRunState>(read.Value);
                        observations.Add(state);
                        if (state.UpdatedAt == t0.AddSeconds(interiorGeneration))
                        {
                            observedInterior.Set();
                        }
                    }
                }
            })).ToArray();

            writer.Join();
            foreach (var reader in readers)
            {
                reader.Join();
            }

            Assert.All(errors, error => Assert.Null(error));
            foreach (var state in reads.SelectMany(observations => observations))
            {
                var generation = (int)(state.UpdatedAt - t0).TotalSeconds;
                Assert.InRange(generation, 1, generationCount);
                AgentReadAssert.SameCanonicalJson(committed[generation - 1], state);
            }

            Thread StartThread(int index, Action run)
            {
                var thread = new Thread(() =>
                {
                    try
                    {
                        start.SignalAndWait();
                        run();
                    }
                    catch (Exception exception)
                    {
                        errors[index] = exception;
                    }
                });
                thread.Start();
                return thread;
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private sealed class Probe : IAgentRunRootProbe
    {
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }

    private sealed class SettableClock : TimeProvider
    {
        internal DateTimeOffset UtcNow { get; set; }

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}
