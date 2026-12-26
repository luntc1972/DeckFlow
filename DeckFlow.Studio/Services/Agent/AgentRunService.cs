using System.Text;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using AgentRevisionExport = DeckFlow.Studio.Models.Agent.AgentRevisionExport;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Reads Workbench runs from the CLI and the host run store.</summary>
internal sealed class AgentRunService(
    AgentRunStoreReader reader,
    ILogger<AgentRunService> logger,
    IAgentCliRunner runner,
    IAgentHostEnvironment host,
    AgentCliLimits limits,
    AgentCliFailureLog failureLog,
    AgentCliFailureJournal journal,
    AgentRunReadCache cache,
    AgentWorkbenchReadStatus readStatus,
    TimeProvider timeProvider,
    IOptionsMonitor<AgentWorkbenchOptions> options,
    Func<AgentCliTempFolder>? createTempFolder = null) : IAgentRunService
{
    internal const string StatusKind = "status";
    internal const string SettingsKind = "settings";
    internal const string SummaryKind = "summary";
    internal const string HistoryKind = "history";
    private const string StoredSettingsFailure =
        "Studio read the run status but could not read the run's stored settings, so nothing was guessed.";

    /// <inheritdoc />
    public async Task<AgentWorkbenchResult<AgentRunSpecDraft>> DraftRunSpecAsync(AgentDraftRunSpecRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var operationId = Guid.NewGuid();
        if (request.Validate() is { } problem)
        {
            return AgentWorkbenchResult<AgentRunSpecDraft>.MalformedInput(operationId, problem);
        }

        AgentCliTempFolder createdFolder;
        try
        {
            createdFolder = createTempFolder is null ? new AgentCliTempFolder(timeProvider, logger) : createTempFolder();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            const string sentence = "Studio could not create a temporary folder for the run spec draft.";
            journal.Record(new AgentCliFailure(sentence, "none", operationId, []));
            logger.LogWarning("Studio could not create a temporary folder for the run spec draft (correlation {CorrelationId}).",
                operationId);
            return AgentWorkbenchResult<AgentRunSpecDraft>.ExecutionFailure(operationId, sentence);
        }

        using var folder = createdFolder;
        var invocation = AgentCliCommands.DraftRunSpec(request, folder.GetPath("run-spec.json"), operationId, limits);
        var run = await runner.RunAsync(invocation, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var parse = AgentCliEnvelopeParser.Parse(run, invocation);
        var mapped = run.Completion == AgentCliCompletion.TimedOut
            ? new AgentCliMappedOutcome(AgentWorkbenchOutcome.TimedOut, null)
            : AgentCliOutcomeMapper.Map(parse, run.ExitCode);
        var schemaVersion = parse.Envelope?.SchemaVersion;
        var unreadableDraft = false;
        var missingSpec = false;
        if (mapped.Outcome == AgentWorkbenchOutcome.Succeeded && parse.Envelope is { } envelope)
        {
            var draft = AgentDraftEnvelopeReader.Read(envelope, out missingSpec);
            if (draft is not null)
            {
                return AgentWorkbenchResult<AgentRunSpecDraft>.Succeeded(
                    operationId, draft, "Drafted a run spec.", schemaVersion: schemaVersion);
            }

            unreadableDraft = true;
            mapped = new(AgentWorkbenchOutcome.ExecutionFailure, null);
        }

        var runRoot = AgentRunRootRules.Normalize(host.GetEnvironmentVariable(IAgentHostEnvironment.RunRootVariable));
        var failure = AgentCliFailures.Create(invocation, run, parse, mapped, runRoot);
        if (unreadableDraft)
        {
            failure = failure with
            {
                Sentence = missingSpec
                    ? $"The agent CLI reply has no data.spec. The CLI is probably older than this Studio. CLI: {run.CliPath}."
                    : "The agent CLI reply did not contain a readable run spec."
            };
        }

        journal.Record(failure);
        failureLog.Log(invocation, run, failure, runRoot);
        return mapped.Outcome switch
        {
            AgentWorkbenchOutcome.MalformedInput => AgentWorkbenchResult<AgentRunSpecDraft>.MalformedInput(
                operationId, failure.Sentence, schemaVersion: schemaVersion),
            AgentWorkbenchOutcome.Rejected => AgentWorkbenchResult<AgentRunSpecDraft>.Rejected(
                operationId, failure.Sentence, mapped.ErrorCode, schemaVersion: schemaVersion),
            AgentWorkbenchOutcome.TimedOut => AgentWorkbenchResult<AgentRunSpecDraft>.TimedOut(
                operationId, failure.Sentence, schemaVersion: schemaVersion),
            _ => AgentWorkbenchResult<AgentRunSpecDraft>.ExecutionFailure(
                operationId, failure.Sentence, schemaVersion: schemaVersion)
        };
    }

    /// <inheritdoc />
    public async Task<AgentRunInitializationResult> InitializeAsync(AgentInitializeRunRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default)
    {
        var operationId = context.OperationId;
        var failureKind = AgentRunInitializationKind.NotCreated;
        try
        {
            if (request.Validate() is { } problem)
            {
                return RecordFailure(AgentWorkbenchOutcome.MalformedInput, problem);
            }

            cancellationToken.ThrowIfCancellationRequested();
            using var folder = createTempFolder is null ? new AgentCliTempFolder(timeProvider, logger) : createTempFolder();
            var spec = AgentWorkbenchSpecJson.SerializeSpec(request.Spec with { RunId = null });
            var budget = AgentWorkbenchSpecJson.SerializeBudget(request.Budget);
            var specPath = await folder.WriteAllTextAsync("run-spec.json", Encoding.UTF8.GetString(spec), cancellationToken);
            var budgetPath = await folder.WriteAllTextAsync("budget.json", Encoding.UTF8.GetString(budget), cancellationToken);
            var invocation = AgentCliCommands.Init(specPath, budgetPath, operationId, limits, options.CurrentValue.ApiKeyFile);

            failureKind = AgentRunInitializationKind.Unknown;
            AgentCliRunResult run;
            try
            {
                run = await runner.RunAsync(invocation, cancellationToken);
            }
            catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
            {
                failureKind = AgentRunInitializationKind.NotCreated;
                return RecordFailure(AgentWorkbenchOutcome.Cancelled, "Initialization was cancelled before the CLI started.", exception);
            }

            if (run.Completion == AgentCliCompletion.AlreadyRunning)
            {
                failureKind = AgentRunInitializationKind.NotCreated;
                return RecordFailure(AgentWorkbenchOutcome.Rejected, "Another run is being created. Try again when it finishes.");
            }

            var parse = AgentCliEnvelopeParser.Parse(run, invocation);
            var (kind, runId, errorReplyReceived) = ClassifyInitialization(run.Completion, parse);
            if (kind == AgentRunInitializationKind.Created)
            {
                return new(kind, runId, AgentWorkbenchOutcome.Succeeded, "Initialized a run.", operationId, false);
            }

            var mapped = AgentCliOutcomeMapper.Map(parse, run.ExitCode);
            var runRoot = AgentRunRootRules.Normalize(host.GetEnvironmentVariable(IAgentHostEnvironment.RunRootVariable));
            var failure = AgentCliFailures.Create(invocation, run, parse, mapped, runRoot);
            journal.Record(failure);
            failureLog.Log(invocation, run, failure, runRoot);
            return new(kind, runId, mapped.Outcome, Message(kind, failure.Sentence), operationId, errorReplyReceived);
        }
        catch (OperationCanceledException exception) when (failureKind == AgentRunInitializationKind.NotCreated &&
                                                           cancellationToken.IsCancellationRequested)
        {
            return RecordFailure(AgentWorkbenchOutcome.Cancelled, "Initialization was cancelled before the CLI started.", exception);
        }
        catch (Exception exception)
        {
            if (failureKind == AgentRunInitializationKind.NotCreated)
            {
                logger.LogWarning(exception, "Studio could not prepare the initialization inputs (correlation {CorrelationId}).",
                    operationId);
                return RecordFailure(AgentWorkbenchOutcome.ExecutionFailure, "Studio could not prepare the initialization inputs.", exception);
            }

            return RecordFailure(AgentWorkbenchOutcome.ExecutionFailure, "Studio could not complete the initialization call.", exception);
        }

        AgentRunInitializationResult RecordFailure(AgentWorkbenchOutcome outcome, string sentence, Exception? exception = null)
        {
            journal.Record(new AgentCliFailure(sentence, "none", operationId,
                exception is null ? [] : [new("Exception type", exception.GetType().Name)]));
            return new(failureKind, null, outcome, Message(failureKind, sentence), operationId, false);
        }

        static string Message(AgentRunInitializationKind kind, string sentence) => kind == AgentRunInitializationKind.Unknown
            ? $"Studio could not confirm whether a run was created. {sentence}"
            : sentence;
    }

    private static (AgentRunInitializationKind Kind, Guid? RunId, bool ErrorReplyReceived) ClassifyInitialization(
        AgentCliCompletion completion, AgentCliEnvelopeParseResult parse) => (completion, parse.Problem, parse.Envelope) switch
        {
            (AgentCliCompletion.FailedToStart, _, _) => (AgentRunInitializationKind.NotCreated, null, false),
            (AgentCliCompletion.Exited, AgentCliEnvelopeProblem.None, { Ok: true, RunId: { } runId }) when runId != Guid.Empty
                => (AgentRunInitializationKind.Created, runId, false),
            (AgentCliCompletion.Exited, AgentCliEnvelopeProblem.None, { Ok: false } reply)
                when !string.IsNullOrWhiteSpace(reply.ErrorCode)
                => (reply.RunId is null ? AgentRunInitializationKind.NotCreated : AgentRunInitializationKind.Unknown, null, true),
            _ => (AgentRunInitializationKind.Unknown, null, false)
        };

    /// <inheritdoc />
    public async Task<AgentWorkbenchResult<AgentRunStatus>> GetStatusAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var operationId = Guid.NewGuid();
        if (runId == Guid.Empty)
        {
            return AgentWorkbenchResult<AgentRunStatus>.MalformedInput(operationId, "Check the inputs for this agent run.");
        }

        var invocation = AgentCliCommands.Status(runId, operationId, limits);
        var run = await runner.RunAsync(invocation, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var parse = AgentCliEnvelopeParser.Parse(run, invocation);
        var mapped = AgentCliOutcomeMapper.Map(parse, run.ExitCode);
        var envelope = parse.Envelope;
        var schemaVersion = envelope?.SchemaVersion;
        var summary = envelope?.Status is { } block ? AgentStatusEnvelopeReader.ReadStatusSummary(block) : null;

        if (mapped.Outcome == AgentWorkbenchOutcome.Succeeded && envelope is not null)
        {
            var stored = reader.ReadRun(runId);
            cancellationToken.ThrowIfCancellationRequested();
            var spec = stored.Value?.RunSpec;
            var settingsReadAt = stored.ReadAt;
            var fresh = stored.Status == AgentRunReadStatus.Ok && spec is not null;

            if (!fresh && !cache.TryGet(runId, SettingsKind, out spec, out settingsReadAt))
            {
                journal.Record(new(StoredSettingsFailure, "none", operationId,
                [
                    new("Command", invocation.ExpectedCommand),
                    new("Stored run read", stored.Status.ToString()),
                    new("Reason", stored.Detail ?? string.Empty)
                ]));
                logger.LogWarning("Agent run {RunId} status {CorrelationId} succeeded but the stored run read returned {ReadStatus}: {Detail}",
                    runId, operationId, stored.Status, stored.Detail);
                return AgentWorkbenchResult<AgentRunStatus>.ExecutionFailure(operationId, StoredSettingsFailure, summary, schemaVersion);
            }

            if (spec is not null && AgentStatusEnvelopeReader.ReadStatus(envelope, spec.Pool.Mode, spec.Authorization.KnowledgeSource) is { } status)
            {
                // Why: Cached settings can identify the run but cannot confirm its deck markers.
                status = status with { Constraints = fresh ? spec.Constraints : null };
                cache.Remember(runId, StatusKind, status, stored.ReadAt);
                readStatus.ClearStale(runId, StatusKind);
                if (fresh)
                {
                    cache.Remember(runId, SettingsKind, spec, settingsReadAt);
                    readStatus.ClearStale(runId, SettingsKind);
                }
                else
                {
                    readStatus.MarkStale(runId, SettingsKind, settingsReadAt);
                }

                return AgentWorkbenchResult<AgentRunStatus>.Succeeded(operationId, status, "Loaded run status.", status.Status, schemaVersion);
            }

            mapped = new(AgentWorkbenchOutcome.ExecutionFailure, null);
        }

        var runRoot = AgentRunRootRules.Normalize(host.GetEnvironmentVariable(IAgentHostEnvironment.RunRootVariable));
        var failure = AgentCliFailures.Create(invocation, run, parse, mapped, runRoot);
        if (envelope is { Ok: true } && run.ExitCode == 0)
        {
            failure = failure with { Sentence = "Studio could not read the run status." };
        }

        journal.Record(failure);
        failureLog.Log(invocation, run, failure, runRoot);
        if (cache.TryGet<AgentRunStatus>(runId, StatusKind, out _, out var lastReadAt))
        {
            readStatus.MarkStale(runId, StatusKind, lastReadAt);
        }

        var message = failure.Sentence;
        return mapped.Outcome switch
        {
            AgentWorkbenchOutcome.Rejected => AgentWorkbenchResult<AgentRunStatus>.Rejected(operationId, message, mapped.ErrorCode, summary, schemaVersion),
            AgentWorkbenchOutcome.Exhausted when mapped.ErrorCode is { } code =>
                AgentWorkbenchResult<AgentRunStatus>.Exhausted(operationId, message, code, summary, schemaVersion),
            AgentWorkbenchOutcome.Stale => AgentWorkbenchResult<AgentRunStatus>.Stale(operationId, message, summary, schemaVersion),
            AgentWorkbenchOutcome.Cancelled => AgentWorkbenchResult<AgentRunStatus>.Cancelled(operationId, message, summary, schemaVersion),
            AgentWorkbenchOutcome.TimedOut => AgentWorkbenchResult<AgentRunStatus>.TimedOut(operationId, message, summary, schemaVersion),
            AgentWorkbenchOutcome.MalformedInput => AgentWorkbenchResult<AgentRunStatus>.MalformedInput(operationId, message, summary, schemaVersion),
            _ => AgentWorkbenchResult<AgentRunStatus>.ExecutionFailure(operationId, message, summary, schemaVersion)
        };
    }

    /// <inheritdoc />
    public Task<AgentWorkbenchResult<IReadOnlyList<AgentRunSummary>>> ListRunsAsync(AgentRunListFilter filter,
        CancellationToken cancellationToken = default)
    {
        var operationId = Guid.NewGuid();
        cancellationToken.ThrowIfCancellationRequested();
        var listing = reader.ListRuns();
        cancellationToken.ThrowIfCancellationRequested();
        if (listing.Status != AgentRunReadStatus.Ok)
        {
            logger.LogWarning("Run listing failed with read status {ReadStatus} (correlation {CorrelationId}).",
                listing.Status, operationId);
            return Task.FromResult(AgentWorkbenchResult<IReadOnlyList<AgentRunSummary>>.ExecutionFailure(
                operationId, AgentWorkbenchMessages.RunFolderUnreadable));
        }

        var readAt = DateTimeOffset.UtcNow;
        var summaries = listing.Runs.ToDictionary(run => run.RunId);
        foreach (var skipped in listing.Skipped)
        {
            logger.LogInformation("Skipped run folder {RunFolder}: {Reason}", skipped.FolderName, skipped.Reason);
        }

        foreach (var run in listing.Runs)
        {
            cache.Remember(run.RunId, SummaryKind, run, readAt);
            readStatus.ClearStale(run.RunId, SummaryKind);
        }

        var skippedCount = 0;
        foreach (var skipped in listing.Skipped)
        {
            if (Guid.TryParse(skipped.FolderName, out var runId) &&
                !summaries.ContainsKey(runId) &&
                cache.TryGet<AgentRunSummary>(runId, SummaryKind, out var cached, out var lastReadAt))
            {
                summaries.Add(runId, cached);
                readStatus.MarkStale(runId, SummaryKind, lastReadAt);
            }
            else
            {
                skippedCount++;
            }
        }

        readStatus.SetSkipped(skippedCount);
        var runs = summaries.Values.Where(run =>
                (filter.Mode is null || run.Mode == filter.Mode) &&
                (filter.State is null || run.State == filter.State))
            .OrderByDescending(run => run.LastActivity)
            .ThenBy(run => run.RunId.ToString("D"), StringComparer.Ordinal)
            .ToArray();
        return Task.FromResult(AgentWorkbenchResult<IReadOnlyList<AgentRunSummary>>.Succeeded(operationId, runs, "Loaded runs."));
    }

    /// <inheritdoc />
    public Task<AgentWorkbenchResult<IReadOnlyList<AgentRunRevisionLineageEntry>>> GetRevisionHistoryAsync(Guid runId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var read = reader.ReadRevisionHistory(runId);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(MapRevisionRead(runId, HistoryKind, read, AgentErrorCode.StateMissing));
    }

    /// <inheritdoc />
    public async Task<AgentWorkbenchResult<AgentRunOutcome>> GetOutcomeAsync(Guid runId,
        CancellationToken cancellationToken = default)
    {
        var operationId = Guid.NewGuid();
        string cause;
        try
        {
            var read = await Task.Run(() => reader.ReadOutcome(runId), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (read.Value is { IsFinalized: true } outcome)
            {
                return AgentWorkbenchResult<AgentRunOutcome>.Succeeded(operationId, outcome, "Loaded finish evidence.");
            }

            cause = read.Detail ?? read.Status.ToString();
        }
        catch (Exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            cause = AgentRunReadStatus.Unreadable.ToString();
        }

        try
        {
            logger.LogWarning("Finish evidence read failed for run {RunId} with cause {Cause}.", runId, cause);
        }
        catch (Exception)
        {
            // A logging provider failure must still leave the owner with a usable run.
        }

        cancellationToken.ThrowIfCancellationRequested();
        return AgentWorkbenchResult<AgentRunOutcome>.ExecutionFailure(operationId, AgentRevisionExport.UnreadableFinishEvidence);
    }

    /// <inheritdoc />
    public Task<AgentWorkbenchResult<AgentRunRevisionDetail>> GetRevisionAsync(Guid runId, Guid revisionId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var read = reader.ReadRevisionDetail(runId, revisionId);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(MapRevisionRead(runId, RevisionKind(revisionId), read, AgentErrorCode.RevisionNotFound));
    }

    internal static string RevisionKind(Guid revisionId) => $"revision:{revisionId:D}";

    private AgentWorkbenchResult<T> MapRevisionRead<T>(Guid runId, string kind, AgentRunRead<T> read, AgentErrorCode missingCode)
    {
        var operationId = Guid.NewGuid();
        if (read.Status == AgentRunReadStatus.Ok && read.Value is { } value)
        {
            cache.Remember(runId, kind, value, read.ReadAt);
            readStatus.ClearStale(runId, kind);
            return AgentWorkbenchResult<T>.Succeeded(operationId, value, "Loaded run revisions.");
        }

        if (read.Status == AgentRunReadStatus.Unreadable && cache.TryGet<T>(runId, kind, out var cached, out var readAt))
        {
            readStatus.MarkStale(runId, kind, readAt);
            return AgentWorkbenchResult<T>.Succeeded(operationId, cached, "Showing the last readable run revisions.");
        }

        logger.LogWarning("Run {RunId} {ReadKind} read failed with read status {ReadStatus} (correlation {CorrelationId}).",
            runId, kind, read.Status, operationId);
        return read.Status switch
        {
            AgentRunReadStatus.NotFound => AgentWorkbenchResult<T>.Rejected(operationId,
                AgentCliErrorText.Sentence(AgentWorkbenchOutcome.Rejected, missingCode), missingCode),
            AgentRunReadStatus.UnsupportedFormat => AgentWorkbenchResult<T>.ExecutionFailure(operationId,
                "A different DeckFlow build wrote this run. Studio could not read its revisions."),
            _ => AgentWorkbenchResult<T>.ExecutionFailure(operationId, AgentWorkbenchMessages.RunFolderUnreadable)
        };
    }
}
