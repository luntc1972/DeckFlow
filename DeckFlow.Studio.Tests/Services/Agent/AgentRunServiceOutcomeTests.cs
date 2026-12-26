using System.Text;
using System.Text.Json;
using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using AgentWorkbenchCoordinator = DeckFlow.Studio.Services.Agent.AgentWorkbenchCoordinator;

namespace DeckFlow.Studio.Tests.Services.Agent;

public sealed class AgentRunServiceOutcomeTests : BunitContext, IDisposable
{
    private const string Uncertainty = "Bracket evidence could not be verified.";
    private readonly string _root = Directory.CreateTempSubdirectory("deckflow-studio-outcome-").FullName;

    [Fact]
    public async Task GetOutcomeAsync_FinalizedRun_ReturnsStoredStoppingReasonAndUncertainty()
    {
        var (runId, _) = WriteFinalizedRun();
        var service = Services.GetRequiredService<IAgentRunService>();

        var result = await service.GetOutcomeAsync(runId);

        Assert.NotNull(result.Value);
        Assert.True(result.Value.IsFinalized);
        Assert.Equal(AgentEvaluationStoppingReason.Satisfied, result.Value.StoppingReason);
        Assert.Equal(Uncertainty, Assert.Single(result.Value.Uncertainties));
    }

    [Theory]
    [InlineData("missing revision blob", AgentErrorCode.StateCorrupt)]
    [InlineData("altered revision blob", AgentErrorCode.StateCorrupt)]
    [InlineData("missing finish blob", AgentErrorCode.StateCorrupt)]
    [InlineData("wrong state hash", AgentErrorCode.StateCorrupt)]
    [InlineData("absent decision revision", AgentErrorCode.RevisionNotFound)]
    [InlineData("missing state", AgentErrorCode.StateMissing)]
    public async Task GetOutcomeAsync_DamagedFinalizedRun_MatchesLockedErrorAndExportsProvisional(
        string damage, AgentErrorCode expected)
    {
        using var logs = new FinishEvidenceLogger();
        Services.AddLogging(builder => builder.AddProvider(logs));
        var (runId, finishPath) = WriteFinalizedRun(includeUncertainty: false);
        var statePath = AgentRunServiceTests.StatePath(_root, runId);
        var directory = Path.GetDirectoryName(statePath)!;
        var store = new AgentRunStore(_root, Services.GetRequiredService<IAgentRunRootProbe>(),
            AgentRunServiceTests.RunClock, retryCount: 0);
        var id = runId.ToString("D");
        var state = Assert.IsType<AgentRunState>(store.Open(id).Value);
        var revisionPath = AgentRunStore.BlobPath(directory, state.RevisionHashes[state.CurrentRevisionId]);
        switch (damage)
        {
            case "missing revision blob":
                File.Delete(revisionPath);
                break;
            case "altered revision blob":
                var bytes = File.ReadAllBytes(revisionPath);
                bytes[0] ^= 1;
                File.WriteAllBytes(revisionPath, bytes);
                break;
            case "missing finish blob":
                File.Delete(finishPath);
                break;
            case "wrong state hash":
                WriteState(state, new string('0', 64));
                break;
            case "absent decision revision":
                var finish = Assert.Single(state.Decisions, decision => decision.Operation == AgentOperation.Finish);
                WriteState(state with
                {
                    Decisions = [.. state.Decisions, finish with
                    {
                        Operation = AgentOperation.Apply,
                        RevisionId = Guid.NewGuid(),
                        EvidenceHashes = []
                    }]
                });
                break;
            case "missing state":
                File.Delete(statePath);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(damage));
        }

        Assert.Equal(expected, store.BuildOutcome(id).Error);
        var before = SnapshotFiles(directory);
        var reader = Services.GetRequiredService<AgentRunStoreReader>();
        var read = reader.ReadOutcome(runId);
        Assert.Equal(AgentRunReadStatus.Unreadable, read.Status);
        Assert.Null(read.Value);
        Assert.Equal(expected.ToString(), read.Detail);
        Assert.Equal(before, SnapshotFiles(directory));

        // Keep status and deck metadata available so even state-envelope damage reaches the export fallback.
        var service = Services.GetRequiredService<IAgentRunService>();
        var agent = new FakeAgentServices(AgentMode.Tune)
        {
            RunId = runId,
            HasFinalRevision = true,
            RevisionGateStatus = AgentEvaluationGateStatus.Passed,
            OutcomeReader = (key, token) => service.GetOutcomeAsync(key, token)
        };
        var coordinator = ActivatorUtilities.CreateInstance<AgentWorkbenchCoordinator>(Services, (IAgentRunService)agent);
        var snapshot = await coordinator.LoadAsync(id);
        Assert.NotNull(snapshot);
        Assert.Null(snapshot.StoppingReason);
        Assert.Equal("Finish evidence could not be read.", Assert.Single(snapshot.FinishEvidenceGaps));
        var export = await coordinator.LoadRevisionExportAsync(snapshot, agent.CurrentRevisionId.ToString(), CancellationToken.None);
        Assert.NotNull(export);
        Assert.Equal(DeckFlow.Studio.Models.Agent.AgentDisplayStatus.Provisional, export.Status);
        Assert.Equal("Finish evidence could not be read.", Assert.Single(export.EvidenceGaps));
        Assert.Equal(before, SnapshotFiles(directory));

        logs.AssertWarning("Finish evidence read failed for run {RunId} with cause {Cause}.",
            new("RunId", runId), new("Cause", expected.ToString()));

        void WriteState(AgentRunState updated, string? hash = null)
        {
            var payload = AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(updated, AgentRunStore.JsonOptions));
            hash ??= AgentHash.Sha256(payload);
            File.WriteAllText(statePath, $$"""{"sha256":"{{hash}}","payload":{{Encoding.UTF8.GetString(payload)}}}""");
        }
    }

    [Fact]
    public async Task GetOutcomeAsync_CalledWithSynchronizationContext_ReadsOffContext()
    {
        var callerContext = new SynchronizationContext();
        var observed = new TaskCompletionSource<SynchronizationContext?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var (runId, _) = WriteFinalizedRun(path =>
        {
            observed.TrySetResult(SynchronizationContext.Current);
            return AgentRunStore.ReadSharedBytes(path);
        });
        var service = Services.GetRequiredService<IAgentRunService>();
        var previous = SynchronizationContext.Current;
        Task<AgentWorkbenchResult<AgentRunOutcome>> pending;
        SynchronizationContext.SetSynchronizationContext(callerContext);
        try
        {
            pending = service.GetOutcomeAsync(runId);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, (await pending).Outcome);
        Assert.True(observed.Task.IsCompletedSuccessfully);
        Assert.Null(await observed.Task);
    }

    [Fact]
    public async Task GetOutcomeAsync_HashValidStateWithNullDecision_ReturnsFailure()
    {
        var (runId, _) = WriteFinalizedRun();
        var path = AgentRunServiceTests.StatePath(_root, runId);
        using var envelope = JsonDocument.Parse(File.ReadAllBytes(path));
        var state = envelope.RootElement.GetProperty("payload").Deserialize<AgentRunState>(AgentRunStore.JsonOptions);
        Assert.NotNull(state);
        var malformed = state with { Decisions = [null!, .. state.Decisions] };
        var payload = AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(malformed, AgentRunStore.JsonOptions));
        var hash = AgentHash.Sha256(payload);
        File.WriteAllText(path, $$"""{"sha256":"{{hash}}","payload":{{Encoding.UTF8.GetString(payload)}}}""");
        Assert.NotNull(Services.GetRequiredService<AgentRunStoreReader>().ReadRun(runId).Value);

        var result = await Services.GetRequiredService<IAgentRunService>().GetOutcomeAsync(runId);

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Null(result.Value);
        Assert.Equal("Finish evidence could not be read.", result.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetOutcomeAsync_LockAbsentOrHeld_ReadsWithoutChangingRunFiles(bool holdLock)
    {
        var (runId, _) = WriteFinalizedRun();
        var directory = Path.GetDirectoryName(AgentRunServiceTests.StatePath(_root, runId))!;
        var lockPath = Path.Combine(directory, "run.lock");
        if (!holdLock)
        {
            File.Delete(lockPath);
        }
        using var runLock = holdLock ? File.Open(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null;
        var tempPath = Path.Combine(directory, $"state.json.tmp-{Guid.NewGuid():D}");
        File.WriteAllText(tempPath, "interrupted write");
        var before = SnapshotFiles(directory);

        var result = await Services.GetRequiredService<IAgentRunService>().GetOutcomeAsync(runId);

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, result.Outcome);
        Assert.Equal(before, SnapshotFiles(directory));
    }

    private static (string Path, DateTime LastWriteTimeUtc)[] SnapshotFiles(string directory) =>
        Directory.EnumerateFileSystemEntries(directory, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).Select(path => (path, File.GetLastWriteTimeUtc(path))).ToArray();

    private (Guid RunId, string FinishBlobPath) WriteFinalizedRun(Func<string, byte[]>? readBytes = null, bool includeUncertainty = true)
    {
        Services.AddSingleton(AgentRunServiceTests.RunClock);
        Services.AddStoreBackedAgentWorkbench(_root);
        if (readBytes is not null)
        {
            Services.AddSingleton(provider => new AgentRunStoreReader(_root,
                provider.GetRequiredService<IAgentRunRootProbe>(), AgentRunServiceTests.RunClock, readBytes, retryCount: 0));
        }
        var (runId, revisionId) = AgentRunServiceTests.WriteRun(_root, Services, AgentMode.Tune);
        var id = runId.ToString("D");
        var store = new AgentRunStore(_root, Services.GetRequiredService<IAgentRunRootProbe>(),
            AgentRunServiceTests.RunClock, retryCount: 0);
        var finished = store.FinishRevision(id, revisionId, evaluation: new()
        {
            Decision = AgentEvaluationDecision.Accepted,
            Reason = "Stored finish evaluation.",
            StoppingReason = AgentEvaluationStoppingReason.Satisfied,
            Gates = includeUncertainty ? [new()
            {
                Status = AgentEvaluationGateStatus.Unknown,
                Reason = Uncertainty
            }] : []
        });
        Assert.Null(finished.Error);

        var state = store.Open(id).Value;
        Assert.NotNull(state);
        var finish = Assert.Single(state.Decisions, decision => decision.Operation == AgentOperation.Finish);
        var runDirectory = Path.GetDirectoryName(AgentRunServiceTests.StatePath(_root, runId))!;
        return (runId, AgentRunStore.BlobPath(runDirectory, Assert.Single(finish.EvidenceHashes)));
    }

    void IDisposable.Dispose()
    {
        try
        {
            base.Dispose();
        }
        finally
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}

internal sealed class FinishEvidenceLogger : ILoggerProvider, ILogger
{
    private readonly CapturingLogger _formatted = new();
    private readonly List<(LogLevel Level, Exception? Exception, KeyValuePair<string, object?>[] State)> _entries = [];

    public ILogger CreateLogger(string categoryName) => this;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => _formatted.IsEnabled(logLevel);

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        _formatted.Log(logLevel, eventId, state, exception, formatter);
        if (state is IEnumerable<KeyValuePair<string, object?>> values)
        {
            _entries.Add((logLevel, exception, values.ToArray()));
        }
    }

    public void AssertWarning(string template, params KeyValuePair<string, object?>[] arguments)
    {
        var entry = Assert.Single(_entries, item => item.Level == LogLevel.Warning
            && item.State.Contains(new("{OriginalFormat}", template)));
        Assert.Null(entry.Exception);
        Assert.Equal(arguments, entry.State.Where(value => value.Key != "{OriginalFormat}").ToArray());
    }

    public void Dispose() { }
}
