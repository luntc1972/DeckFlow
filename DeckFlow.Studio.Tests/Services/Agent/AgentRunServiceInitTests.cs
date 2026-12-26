using System.Text;
using System.Text.Json;
using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Services.Agent;
using DeckFlow.Studio.ViewModels.Agent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using static DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests;
using FakeProcess = DeckFlow.Studio.Tests.FakeAgentCliProcessStarter.FakeProcess;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Exercises Studio initialization and its CLI boundary.</summary>
public sealed class AgentRunServiceInitTests : BunitContext, IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("deckflow-studio-init-").FullName;
    private readonly FakeAgentCliProcessStarter _starter = new();
    private IAgentRunService RunService => Services.GetRequiredService<IAgentRunService>();
    private AgentCliFailureJournal Journal => Services.GetRequiredService<AgentCliFailureJournal>();
    private AgentWorkbenchCoordinator Coordinator => Services.GetRequiredService<AgentWorkbenchCoordinator>();
    private AgentRunSetupCoordinator Setup => Services.GetRequiredService<AgentRunSetupCoordinator>();
    private AgentWorkbenchSessionState Session => Services.GetRequiredService<AgentWorkbenchSessionState>();

    /// <summary>Checks which processes receive the configured key file path at the start boundary.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InitializeAsync_ConfiguredApiKeyFile_PassesExactTextOnlyToInit(bool absolutePath)
    {
        const string keyFileVariable = "DECKFLOW_AGENT_API_KEY_FILE";
        const string keyValueVariable = "DECKFLOW_AGENT_API_KEY";
        var madeUpPath = System.IO.Path.Combine("made-up-credentials", "missing.key");
        var configuredPath = absolutePath ? System.IO.Path.Combine(_root, madeUpPath) : $" {madeUpPath} ";
        RegisterProcessRunner();
        Services.GetRequiredService<IConfiguration>()["AgentWorkbench:ApiKeyFile"] = configuredPath;
        var host = Assert.IsType<FakeAgentHostEnvironment>(Services.GetRequiredService<IAgentHostEnvironment>());
        host.Variables[keyFileVariable] = "parent-key-file";
        host.Variables[keyValueVariable] = "parent-key-value";

        var runId = Guid.NewGuid();
        var init = QueueReply(SuccessReply(runId), exitCode: 0);
        init.Exit();
        var status = QueueReply("", exitCode: 1);
        status.Exit();
        var draft = QueueReply("", exitCode: 1);
        draft.Exit();
        var other = QueueReply("", exitCode: 1);
        other.Exit();

        await RunService.InitializeAsync(InitializeRequest(), CreateContext());
        await RunService.GetStatusAsync(runId);
        await RunService.DraftRunSpecAsync(new()
        {
            SourceKind = AgentDraftDeckSourceKind.DecklistText,
            Source = "1 Sol Ring",
        });
        await Services.GetRequiredService<IAgentCliRunner>().RunAsync(new(
            ["agent", "other"], AgentCliCallKind.ReadOnly, AgentCliEnvelopeFamily.Agent,
            "other", RunId: null, Guid.NewGuid(), Stdin: null, Timeout: null));

        var calls = _starter.Calls.ToArray();
        Assert.Equal(new[] { "init", "status", "draft-run-spec", "other" },
            calls.Select(call => call.ArgumentList[1]));
        Assert.Equal(configuredPath, calls[0].Environment[keyFileVariable]);
        Assert.All(calls, call =>
        {
            Assert.False(call.Environment.ContainsKey(keyValueVariable));
            Assert.DoesNotContain(call.ArgumentList, argument => argument.Contains(configuredPath, StringComparison.Ordinal));
        });
        Assert.All(calls.Skip(1), call =>
        {
            Assert.False(call.Environment.ContainsKey(keyFileVariable));
            Assert.DoesNotContain(call.ArgumentList, argument => argument.Contains(keyFileVariable, StringComparison.Ordinal));
            Assert.DoesNotContain(call.Environment.Values, value => value?.Contains(configuredPath, StringComparison.Ordinal) == true);
        });
        Assert.All(new[] { init, status, draft, other }, process =>
        {
            var stdin = Encoding.UTF8.GetString(process.StdinBytes);
            Assert.DoesNotContain(configuredPath, stdin);
            Assert.DoesNotContain(keyFileVariable, stdin);
        });
    }

    /// <summary>Checks the actual process arguments, reviewed budget, assigned ID, and temporary input cleanup.</summary>
    [Fact]
    public async Task InitializeAsync_ValidReview_ReturnsAssignedIdAndDeletesInputs()
    {
        RegisterProcessRunner();
        var runId = Guid.NewGuid();
        var process = QueueReply(SuccessReply(runId), exitCode: 0);
        var request = InitializeRequest(Guid.NewGuid()) with
        {
            Budget = new()
            {
                Observations = 8,
                Proposals = 5,
                AcceptedRevisions = 3,
                Duration = TimeSpan.FromSeconds(90),
            },
        };
        var context = CreateContext();

        var call = RunService.InitializeAsync(request, context);
        string? folder = null;
        try
        {
            await WaitForStartAsync(call);
            var args = Assert.Single(_starter.Calls).ArgumentList;
            Assert.Equal(4, args.Count);
            Assert.Equal("agent", args[0]);
            Assert.Equal("init", args[1]);
            Assert.True(System.IO.Path.IsPathFullyQualified(args[2]));
            Assert.True(System.IO.Path.IsPathFullyQualified(args[3]));
            folder = System.IO.Path.GetDirectoryName(args[2]);
            Assert.NotNull(folder);
            Assert.Equal(folder, System.IO.Path.GetDirectoryName(args[3]));
            Assert.Equal(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "deckflow-studio-agent"),
                System.IO.Path.GetDirectoryName(folder));
            using var spec = JsonDocument.Parse(File.ReadAllBytes(args[2]));
            Assert.False(spec.RootElement.TryGetProperty("runId", out _));
            using var budget = JsonDocument.Parse(File.ReadAllBytes(args[3]));
            Assert.Equal(8, budget.RootElement.GetProperty("observations").GetInt32());
            Assert.Equal(5, budget.RootElement.GetProperty("proposals").GetInt32());
            Assert.Equal(3, budget.RootElement.GetProperty("acceptedRevisions").GetInt32());
            Assert.Equal(1.5, budget.RootElement.GetProperty("durationMinutes").GetDouble());
            var registry = Services.GetRequiredService<AgentCliInFlightRegistry>();
            Assert.Equal(context.OperationId, Assert.Single(registry.Running(Guid.Empty)).OperationId);
        }
        finally
        {
            process.Exit();
        }

        var result = await call;
        Assert.Equal(AgentRunInitializationKind.Created, result.Kind);
        Assert.Equal(runId, result.RunId);
        Assert.Equal(AgentWorkbenchOutcome.Succeeded, result.Outcome);
        Assert.Equal(context.OperationId, result.OperationId);
        Assert.False(result.ErrorReplyReceived);
        Assert.Null(Journal.Find(context.OperationId));
        Assert.False(Directory.Exists(folder));
        Assert.Single(_starter.Calls);
    }

    /// <summary>Checks that an echoed key file path is removed from failed initialization diagnostics.</summary>
    [Theory]
    [InlineData("private-token", "private-token", "none")]
    [InlineData("private-token", "failed-private-token", "none")]
    [InlineData("private-token", "PRIVATE-TOKEN", "none")]
    [InlineData("Private Key [1]+.txt", "InvalidRunInput", "InvalidRunInput")]
    [InlineData("token", "InvalidRunInput", "InvalidRunInput")]
    public async Task InitializeAsync_FailureEchoesApiKeyFile_RedactsDiagnostics(
        string configuredPath, string errorCode, string expectedCode)
    {
        RegisterProcessRunner();
        using var logs = new CapturingLoggerProvider();
        Services.AddLogging(logging => logging.AddProvider(logs));
        Services.GetRequiredService<IConfiguration>()["AgentWorkbench:ApiKeyFile"] = configuredPath;
        var echo = configuredPath.ToUpperInvariant();
        var stdout = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            command = "init",
            ok = false,
            error = new
            {
                code = errorCode,
                message = $"Could not use {echo}."
            }
        });
        QueueReply(stdout, exitCode: 4, stderr: $"Could not read {echo}.\ntoken=example-secret-value").Exit();
        var context = CreateContext();

        var result = await RunService.InitializeAsync(InitializeRequest(), context);

        var failure = AssertRecordedFailure(context, result);
        Assert.Equal(expectedCode, failure.CliErrorCode);
        Assert.Contains(failure.Details, detail => detail.Label == "Error code" && detail.Value == expectedCode);
        Assert.Contains(failure.Details, detail => detail.Label == "Message" && detail.Value == "Could not use <redacted>.");
        Assert.All(failure.Details, detail => Assert.DoesNotContain(configuredPath, detail.Value, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(configuredPath, failure.Sentence, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(configuredPath, result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(logs.Logger.Entries, entry => entry.Level == LogLevel.Warning &&
            entry.Message.Contains($"code {expectedCode},", StringComparison.Ordinal) &&
            entry.Message.Contains("stderr Could not read <redacted>.", StringComparison.Ordinal));
        Assert.All(logs.Logger.Entries, entry =>
        {
            Assert.DoesNotContain(configuredPath, entry.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("example-secret-value", entry.Message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task InitializeAsync_FailedReplyWarningsEchoKeyFile_RedactsWarnings()
    {
        const string keyFile = "zebra-dir/home/creds.txt";
        RegisterProcessRunner();
        Services.GetRequiredService<IConfiguration>()["AgentWorkbench:ApiKeyFile"] = keyFile;
        var stdout = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            command = "init",
            ok = false,
            error = new
            {
                code = "InvalidRunInput"
            },
            warnings = new[] { $"Could not read {keyFile}." }
        });
        QueueReply(stdout, exitCode: 4).Exit();
        var context = CreateContext();

        var result = await RunService.InitializeAsync(InitializeRequest(), context);

        var failure = AssertRecordedFailure(context, result);
        Assert.Contains(new AgentCliFailureDetail("Warnings", "Could not read <redacted>"), failure.Details);
        Assert.All(failure.Details, detail => Assert.DoesNotContain("zebra-dir", detail.Value));
        Assert.DoesNotContain("zebra-dir", failure.Sentence);
    }

    /// <summary>Checks that warnings and standard error from a successful initialization stay private.</summary>
    [Fact]
    public async Task InitializeAsync_SuccessEchoesApiKeyFile_OmitsWarningsFromDiagnostics()
    {
        RegisterProcessRunner();
        using var logs = new CapturingLoggerProvider();
        Services.AddLogging(logging => logging.AddProvider(logs));
        const string configuredPath = "Private Key [1]+.txt";
        Services.GetRequiredService<IConfiguration>()["AgentWorkbench:ApiKeyFile"] = configuredPath;
        var runId = Guid.NewGuid();
        var stdout = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            command = "init",
            ok = true,
            runId,
            warnings = new[] { $"Using {configuredPath}." }
        });
        QueueReply(stdout, exitCode: 0, stderr: $"Using {configuredPath}.").Exit();
        var context = CreateContext();

        var result = await RunService.InitializeAsync(InitializeRequest(), context);

        Assert.Equal(AgentRunInitializationKind.Created, result.Kind);
        Assert.Equal(runId, result.RunId);
        Assert.DoesNotContain(configuredPath, result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Null(Journal.Find(context.OperationId));
        Assert.All(logs.Logger.Entries, entry =>
            Assert.DoesNotContain(configuredPath, entry.Message, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Classifies only complete error replies as evidence about whether creation happened.</summary>
    [Theory]
    [InlineData("""{"schemaVersion":1,"command":"init","ok":false,"error":{"code":"InvalidRunInput"}}""", AgentRunInitializationKind.NotCreated, true)]
    [InlineData("""{"schemaVersion":1,"command":"init","ok":false,"runId":"5dbb6369-4415-42f2-8a60-0f100fc0e03b","error":{"code":"RunAlreadyExists"}}""", AgentRunInitializationKind.Unknown, true)]
    [InlineData("""{"schemaVersion":1,"command":"init","ok":true}""", AgentRunInitializationKind.Unknown, false)]
    [InlineData("""{"schemaVersion":1,"command":"init","ok":true,"runId":"00000000-0000-0000-0000-000000000000"}""", AgentRunInitializationKind.Unknown, false)]
    [InlineData("""{"schemaVersion":1,"command":"init","runId":"5dbb6369-4415-42f2-8a60-0f100fc0e03b"}""", AgentRunInitializationKind.Unknown, false)]
    [InlineData("""{"schemaVersion":1,"command":"init","ok":"true","runId":"5dbb6369-4415-42f2-8a60-0f100fc0e03b"}""", AgentRunInitializationKind.Unknown, false)]
    [InlineData("""{"schemaVersion":1,"command":"init","ok":false,"error":{"code":""}}""", AgentRunInitializationKind.Unknown, false)]
    [InlineData("""{"schemaVersion":1,"command":"init","ok":false}""", AgentRunInitializationKind.Unknown, false)]
    [InlineData("""{"schemaVersion":1,"command":"status","ok":false,"error":{"code":"InvalidRunInput"}}""", AgentRunInitializationKind.Unknown, false)]
    [InlineData("""{"schemaVersion":1,"command":"init","ok":""", AgentRunInitializationKind.Unknown, false)]
    [InlineData("""{"schemaVersion":1,"command":"init","ok":false,"error":""", AgentRunInitializationKind.Unknown, false)]
    [InlineData("not JSON", AgentRunInitializationKind.Unknown, false)]
    [InlineData("", AgentRunInitializationKind.Unknown, false)]
    public async Task InitializeAsync_CliExit_ClassifiesReplyWithoutRetry(
        string stdout, AgentRunInitializationKind kind, bool errorReplyReceived)
    {
        RegisterProcessRunner();
        using var logs = new CapturingLoggerProvider();
        Services.AddLogging(logging => logging.AddProvider(logs));
        QueueReply(stdout, exitCode: 4).Exit();
        var context = CreateContext();

        var result = await RunService.InitializeAsync(InitializeRequest(), context);

        Assert.Equal(kind, result.Kind);
        Assert.Null(result.RunId);
        Assert.Equal(errorReplyReceived, result.ErrorReplyReceived);
        AssertRecordedFailure(context, result);
        Assert.Contains(logs.Logger.Entries, entry => entry.Level == LogLevel.Warning &&
            entry.Message.Contains($"Agent CLI call {result.OperationId} init failed:", StringComparison.Ordinal));
        Assert.Single(_starter.Calls);
    }

    /// <summary>Distinguishes an absent executable from a refused start and initiates no retry.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task InitializeAsync_CliDidNotStart_ReturnsNotCreated(bool cliExists, int attempts)
    {
        RegisterProcessRunner(cliExists);
        _starter.StartFailure = new System.ComponentModel.Win32Exception();

        var context = CreateContext();
        var result = await RunService.InitializeAsync(InitializeRequest(), context);

        Assert.Equal(AgentRunInitializationKind.NotCreated, result.Kind);
        Assert.Null(result.RunId);
        Assert.False(result.ErrorReplyReceived);
        Assert.Equal(attempts, _starter.Calls.Count);
        AssertRecordedFailure(context, result);
    }

    /// <summary>Confirms that Studio records its own validation refusal before invoking the CLI.</summary>
    [Theory]
    [InlineData(true, "Run ID must be nonempty.")]
    [InlineData(false, "Card IDs must be nonempty.")]
    public async Task InitializeAsync_InvalidReview_RecordsMalformedInputWithoutStarting(bool invalidRunId, string message)
    {
        RegisterProcessRunner();
        var request = InvalidRequest(invalidRunId);
        var context = CreateContext();

        var result = await RunService.InitializeAsync(request, context);

        Assert.Equal(AgentRunInitializationKind.NotCreated, result.Kind);
        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Equal(message, result.Message);
        Assert.Equal(context.OperationId, result.OperationId);
        Assert.False(result.ErrorReplyReceived);
        Assert.Equal(message, AssertRecordedFailure(context, result).Sentence);
        Assert.Empty(_starter.Calls);
    }

    /// <summary>Checks a write refusal using the real temporary-folder writer.</summary>
    [Fact]
    public async Task InitializeAsync_InputFileAlreadyExists_ReturnsNotCreatedAndCleansUp()
    {
        RegisterProcessRunner();
        using var folder = new AgentCliTempFolder(TimeProvider.System, NullLogger.Instance);
        var specPath = await folder.WriteAllTextAsync("run-spec.json", "existing", CancellationToken.None);
        var service = ActivatorUtilities.CreateInstance<AgentRunService>(Services, (Func<AgentCliTempFolder>)(() => folder));

        var context = CreateContext();
        var result = await service.InitializeAsync(InitializeRequest(), context);

        Assert.Equal(AgentRunInitializationKind.NotCreated, result.Kind);
        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.False(result.ErrorReplyReceived);
        Assert.Empty(_starter.Calls);
        Assert.False(Directory.Exists(System.IO.Path.GetDirectoryName(specPath)));
        AssertExceptionType(context, result, nameof(IOException));
    }

    /// <summary>Checks that a cancelled request starts no CLI process.</summary>
    [Fact]
    public async Task InitializeAsync_CancelledBeforeStart_ReturnsNotCreated()
    {
        RegisterProcessRunner();

        var context = CreateContext();
        var result = await RunService.InitializeAsync(InitializeRequest(), context, new CancellationToken(true));

        Assert.Equal(AgentRunInitializationKind.NotCreated, result.Kind);
        Assert.Equal(AgentWorkbenchOutcome.Cancelled, result.Outcome);
        AssertExceptionType(context, result, nameof(OperationCanceledException));
        Assert.False(result.ErrorReplyReceived);
        Assert.Empty(_starter.Calls);
    }

    [Fact]
    public async Task InitializeAsync_CancelledDuringFolderCreation_CancelsInputWriteBeforeStarting()
    {
        RegisterProcessRunner();
        using var cancellation = new CancellationTokenSource();
        using var folder = new AgentCliTempFolder(TimeProvider.System, NullLogger.Instance);
        // An uncancelled write would fail on the existing input before reaching the budget write.
        await folder.WriteAllTextAsync("run-spec.json", "existing", CancellationToken.None);
        var service = ActivatorUtilities.CreateInstance<AgentRunService>(Services, (Func<AgentCliTempFolder>)(() =>
        {
            cancellation.Cancel();
            return folder;
        }));

        var context = CreateContext();
        var result = await service.InitializeAsync(InitializeRequest(), context, cancellation.Token);

        Assert.Equal(AgentRunInitializationKind.NotCreated, result.Kind);
        Assert.Equal(AgentWorkbenchOutcome.Cancelled, result.Outcome);
        AssertExceptionType(context, result, nameof(OperationCanceledException));
        Assert.Empty(_starter.Calls);
    }

    /// <summary>Checks that an exception from the runner is uncertain unless caller cancellation prevented the start.</summary>
    [Theory]
    [InlineData(false, false, AgentRunInitializationKind.Unknown)]
    [InlineData(false, true, AgentRunInitializationKind.Unknown)]
    [InlineData(true, false, AgentRunInitializationKind.Unknown)]
    [InlineData(true, true, AgentRunInitializationKind.NotCreated)]
    public async Task InitializeAsync_RunnerThrows_ClassifiesByCallerCancellation(
        bool cancellationException, bool cancelCaller, AgentRunInitializationKind kind)
    {
        using var cancellation = new CancellationTokenSource();
        var runner = new ThrowingRunner(() =>
        {
            if (cancelCaller)
            {
                cancellation.Cancel();
            }

            return cancellationException ? new OperationCanceledException() : new IOException("Observation failed.");
        });
        Services.AddStoreBackedAgentWorkbench(_root);
        Services.AddSingleton<IAgentCliRunner>(runner);

        var context = CreateContext();
        var result = await RunService.InitializeAsync(InitializeRequest(), context, cancellation.Token);

        Assert.Equal(kind, result.Kind);
        Assert.Null(result.RunId);
        Assert.False(result.ErrorReplyReceived);
        Assert.Equal(1, runner.Calls);
        Assert.Equal(cancellation.Token, runner.Token);
        var failure = AssertExceptionType(context, result,
            cancellationException ? nameof(OperationCanceledException) : nameof(IOException));
        Assert.DoesNotContain("Observation failed.", failure.Sentence);
        Assert.DoesNotContain(failure.Details, detail => detail.Value.Contains("Observation failed.", StringComparison.Ordinal));
        Assert.Empty(_starter.Calls);
    }

    /// <summary>Rejects truncated output even when the captured bytes form a valid success reply.</summary>
    [Fact]
    public async Task InitializeAsync_TruncatedOutput_ReturnsUnknown()
    {
        RegisterProcessRunner();
        var reply = SuccessReply(Guid.NewGuid());
        Services.AddSingleton(AgentCliLimits.Default with { StdoutCapBytes = Encoding.UTF8.GetByteCount(reply) });
        QueueReply(reply + " ", exitCode: 0).Exit();

        var context = CreateContext();
        var result = await RunService.InitializeAsync(InitializeRequest(), context);

        Assert.Equal(AgentRunInitializationKind.Unknown, result.Kind);
        Assert.Null(result.RunId);
        Assert.False(result.ErrorReplyReceived);
        Assert.Single(_starter.Calls);
        AssertRecordedFailure(context, result);
    }

    /// <summary>Checks that an unrecognized completion or read-only timeout cannot imply creation did not occur.</summary>
    [Theory]
    [InlineData((int)AgentCliCompletion.TimedOut)]
    [InlineData(int.MaxValue)]
    public async Task InitializeAsync_UnexpectedCompletion_ReturnsUnknown(int completion)
    {
        var runner = new FakeAgentCliRunner();
        runner.Enqueue(new AgentCliRunResult(Guid.Empty, (AgentCliCompletion)completion, 0,
            Encoding.UTF8.GetBytes(SuccessReply(Guid.NewGuid())), false, string.Empty, TimeSpan.Zero,
            string.Empty, null, null));
        Services.AddStoreBackedAgentWorkbench(_root);
        Services.AddSingleton<IAgentCliRunner>(runner);
        var context = CreateContext();

        var result = await RunService.InitializeAsync(InitializeRequest(), context);

        Assert.Equal(AgentRunInitializationKind.Unknown, result.Kind);
        Assert.Null(result.RunId);
        Assert.False(result.ErrorReplyReceived);
        AssertRecordedFailure(context, result);
        Assert.Single(runner.Invocations);
        Assert.Empty(_starter.Calls);
    }

    /// <summary>Checks that a late error produces one warning without replacing the notice in the journal.</summary>
    [Theory]
    [InlineData(null, "InvalidRunInput", "InvalidRunInput")]
    [InlineData("private-token", "private-token", "none")]
    [InlineData("private-token", "failed-private-token", "none")]
    [InlineData("private-token", "PRIVATE-TOKEN", "none")]
    public async Task InitializeAsync_ProcessOutlivesNotice_ReturnsUnknownWithoutRetry(
        string? configuredPath, string errorCode, string expectedCode)
    {
        RegisterProcessRunner();
        var clock = new ManualAgentTimeProvider();
        Services.AddSingleton<TimeProvider>(clock);
        using var cancellation = new CancellationTokenSource();
        var logger = new InitRunnerLogger();
        Services.AddSingleton<ILogger<AgentCliRunner>>(logger);
        Services.GetRequiredService<IConfiguration>()["AgentWorkbench:ApiKeyFile"] = configuredPath;
        var process = QueueReply(
            $$"""{"schemaVersion":1,"command":"init","ok":false,"error":{"code":"{{errorCode}}"} }""",
            exitCode: 4, stderr: configuredPath);
        var registry = Services.GetRequiredService<AgentCliInFlightRegistry>();
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var subscription = registry.SubscribeCompleted(Guid.Empty, _ => completed.TrySetResult());
        var context = CreateContext();
        var call = RunService.InitializeAsync(InitializeRequest(), context, cancellation.Token);
        AgentCliFailure? noticeFailure = null;
        try
        {
            await WaitForStartAsync(call);
            var notice = AgentCliLimits.Default.StillRunningNotice;
            await clock.WaitForTimerAsync(notice);
            cancellation.Cancel();
            clock.Advance(notice);

            var result = await call;

            Assert.Equal(AgentRunInitializationKind.Unknown, result.Kind);
            Assert.False(result.ErrorReplyReceived);
            Assert.Null(result.RunId);
            Assert.Contains("Studio is still initializing a run.", result.Message);
            noticeFailure = AssertRecordedFailure(context, result);
            Assert.Empty(logger.Warnings);
            Assert.Equal(0, process.KillCount);
            Assert.Single(registry.Running(Guid.Empty));
            var args = Assert.Single(_starter.Calls).ArgumentList;
            Assert.False(Directory.Exists(System.IO.Path.GetDirectoryName(args[2])));
        }
        finally
        {
            process.Exit();
        }

        await completed.Task;
        Assert.Empty(registry.Running(Guid.Empty));
        var warning = Assert.Single(logger.Warnings);
        Assert.Contains($"Agent CLI call {context.OperationId} init failed: completion Exited, exit 4, code {expectedCode},",
            warning);
        if (configuredPath is not null)
        {
            Assert.Contains("stderr <redacted>", warning);
            Assert.DoesNotContain(configuredPath, warning, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Same(noticeFailure, Journal.Find(context.OperationId));
        Assert.Equal(0, process.KillCount);
        Assert.Single(_starter.Calls);
    }

    /// <summary>Checks that cancellation after start still allows init to return its assigned ID.</summary>
    [Fact]
    public async Task InitializeAsync_CallerCancelsAfterStart_ReturnsCreatedWithoutRetry()
    {
        RegisterProcessRunner();
        var clock = new ManualAgentTimeProvider();
        Services.AddSingleton<TimeProvider>(clock);
        using var cancellation = new CancellationTokenSource();
        var runId = Guid.NewGuid();
        var process = QueueReply(SuccessReply(runId), exitCode: 0);
        var context = CreateContext();
        var call = RunService.InitializeAsync(InitializeRequest(), context, cancellation.Token);
        try
        {
            await WaitForStartAsync(call);
            cancellation.Cancel();
        }
        finally
        {
            process.Exit();
        }

        var result = await call;

        Assert.Equal(AgentRunInitializationKind.Created, result.Kind);
        Assert.Equal(runId, result.RunId);
        Assert.Equal(context.OperationId, result.OperationId);
        Assert.False(result.ErrorReplyReceived);
        Assert.Equal(0, process.KillCount);
        Assert.Single(_starter.Calls);
        Assert.Null(Journal.Find(context.OperationId));
    }

    /// <summary>Confirms that two scopes share the init reservation and only one process starts.</summary>
    [Fact]
    public async Task InitializeAsync_AnotherScopeIsInitializing_ReturnsNotCreatedWithoutStarting()
    {
        RegisterProcessRunner();
        using var firstScope = Services.CreateScope();
        using var secondScope = Services.CreateScope();
        var first = firstScope.ServiceProvider.GetRequiredService<IAgentRunService>();
        var second = secondScope.ServiceProvider.GetRequiredService<IAgentRunService>();
        var firstJournal = firstScope.ServiceProvider.GetRequiredService<AgentCliFailureJournal>();
        var secondJournal = secondScope.ServiceProvider.GetRequiredService<AgentCliFailureJournal>();
        var runId = Guid.NewGuid();
        var process = QueueReply(SuccessReply(runId), exitCode: 0);
        var registry = Services.GetRequiredService<AgentCliInFlightRegistry>();
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var subscription = registry.SubscribeCompleted(Guid.Empty, _ => released.TrySetResult());
        var firstContext = CreateContext();
        var firstCall = first.InitializeAsync(InitializeRequest(), firstContext);
        try
        {
            await WaitForStartAsync(firstCall);

            var duplicateContext = CreateContext();
            var duplicate = await second.InitializeAsync(InitializeRequest(), duplicateContext);

            Assert.Equal(AgentRunInitializationKind.NotCreated, duplicate.Kind);
            Assert.Null(duplicate.RunId);
            Assert.False(duplicate.ErrorReplyReceived);
            Assert.Equal("Another run is being created. Try again when it finishes.", duplicate.Message);
            AssertRecordedFailure(duplicateContext, duplicate, secondJournal);
            Assert.Single(_starter.Calls);
        }
        finally
        {
            process.Exit();
        }

        Assert.Equal(runId, (await firstCall).RunId);
        Assert.Null(firstJournal.Find(firstContext.OperationId));
        Assert.Single(_starter.Calls);
        await released.Task;
        Assert.Empty(registry.Running(Guid.Empty));

        var nextRunId = Guid.NewGuid();
        QueueReply(SuccessReply(nextRunId), exitCode: 0).Exit();
        var nextContext = CreateContext();
        var next = await second.InitializeAsync(InitializeRequest(), nextContext);

        Assert.Equal(AgentRunInitializationKind.Created, next.Kind);
        Assert.Equal(nextRunId, next.RunId);
        Assert.False(next.ErrorReplyReceived);
        Assert.Null(secondJournal.Find(nextContext.OperationId));
        Assert.Equal(2, _starter.Calls.Count);
    }

    /// <summary>Checks that the coordinator leaves selection empty when initialization cannot confirm creation.</summary>
    [Fact]
    public async Task InitializeAsync_ExistingRunIdInError_DoesNotSelectOrLoadIt()
    {
        RegisterProcessRunner();
        QueueReply($$$"""{"schemaVersion":1,"command":"init","ok":false,"runId":"{{{Guid.NewGuid()}}}","error":{"code":"RunAlreadyExists"}}""",
            exitCode: 4).Exit();

        BeginSetupDraft();
        await Setup.InitializeAsync(InitializeRequest());

        Assert.Null(Session.LastRunId);
        Assert.Equal("init", Assert.Single(_starter.Calls).ArgumentList[1]);
    }

    /// <summary>Checks that a confirmed ID is selected and loaded via the ordinary status command.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InitializeAsync_ConfirmedCreation_SelectsRunAndReadsStatus(bool statusSucceeds)
    {
        RegisterProcessRunner();
        var (runId, revisionId) = WriteRun(_root, Services, AgentMode.Tune);
        QueueReply(SuccessReply(runId), exitCode: 0).Exit();
        QueueReply(statusSucceeds ? StatusReply(runId, revisionId) : "", exitCode: statusSucceeds ? 0 : 1).Exit();

        var draft = BeginSetupDraft();
        await Setup.InitializeAsync(InitializeRequest());

        Assert.Equal("Initialized a run.", draft.InitializeResult?.Message);
        var navigationTarget = Assert.IsType<string>(Session.LastRunId);
        Assert.Equal(runId.ToString(), navigationTarget);
        await Coordinator.LoadAsync(navigationTarget);
        Assert.Equal(new[] { "init", "status" }, _starter.Calls.Select(call => call.ArgumentList[1]));
        Assert.Contains(runId.ToString(), _starter.Calls.Last().ArgumentList);
        if (statusSucceeds)
        {
            Assert.NotNull(Coordinator.GetSnapshot(runId.ToString()));
        }
        else
        {
            Assert.NotNull(Coordinator.GetLoadFailure(runId.ToString()));
        }
    }

    /// <summary>Checks that an absent review records no result and an invalid review records feedback, with zero starts for either.</summary>
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "Run ID must be nonempty.")]
    public async Task InitializeAsync_NoValidReview_DoesNotStartAndRecordsInvalidReviewFeedback(bool invalid, string? expected)
    {
        RegisterProcessRunner();

        var draft = BeginSetupDraft();
        await Setup.InitializeAsync(invalid ? InvalidRequest(invalidRunId: true) : null);

        if (invalid)
        {
            Assert.Equal(expected, draft.InitializeResult?.Message);
        }
        else
        {
            Assert.Null(draft.InitializeResult);
        }

        Assert.Null(Session.LastRunId);
        Assert.Empty(_starter.Calls);
    }

    [Fact]
    public async Task InitializeAsync_InvalidReviewThroughCoordinator_RecordsMalformedInput()
    {
        RegisterProcessRunner();
        Guid? operationId = null;
        Services.AddSingleton<IAgentRunService>(new InitRunService((request, context, token) =>
        {
            operationId = context.OperationId;
            var service = ActivatorUtilities.CreateInstance<AgentRunService>(Services);
            return service.InitializeAsync(request, context, token);
        }));

        var draft = BeginSetupDraft();
        await Setup.InitializeAsync(InvalidRequest(invalidRunId: true));

        var correlationId = Assert.IsType<Guid>(operationId);
        var failure = Assert.IsType<AgentCliFailure>(Journal.Find(correlationId));
        Assert.Equal("Run ID must be nonempty.", failure.Sentence);
        Assert.Equal(failure.Sentence, draft.InitializeResult?.Message);
        Assert.Empty(_starter.Calls);
    }

    [Fact]
    public async Task InitializeAsync_UnknownResultWithRunId_DoesNotSelectOrLoadIt()
    {
        RegisterProcessRunner();
        var runId = Guid.NewGuid();
        const string feedback = "Creation could not be confirmed.";
        Services.AddSingleton<IAgentRunService>(new InitRunService((_, context, _) =>
            Task.FromResult(new AgentRunInitializationResult(AgentRunInitializationKind.Unknown, runId,
                AgentWorkbenchOutcome.ExecutionFailure, feedback, context.OperationId, ErrorReplyReceived: false))));

        var draft = BeginSetupDraft();
        await Setup.InitializeAsync(InitializeRequest());

        Assert.Equal(feedback, draft.InitializeResult?.Message);
        Assert.Null(Session.LastRunId);
    }

    private AgentRunDraftState BeginSetupDraft()
    {
        var draft = new AgentRunDraftState();
        Session.Draft = (draft, 0);
        return draft;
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

    private void RegisterProcessRunner(bool cliExists = true)
    {
        var cli = System.IO.Path.Combine(_root, AgentCliLocator.DefaultFileName);
        if (cliExists)
        {
            File.WriteAllBytes(cli, []);
        }

        Services.AddStoreBackedAgentWorkbench(_root, cli);
        Services.AddSingleton<IAgentCliProcessStarter>(_starter);
    }

    private AgentCliFailure AssertRecordedFailure(
        AgentWorkbenchOperationContext context, AgentRunInitializationResult result, AgentCliFailureJournal? journal = null)
    {
        Assert.Equal(context.OperationId, result.OperationId);
        Assert.Null(result.RunId);
        return Assert.IsType<AgentCliFailure>((journal ?? Journal).Find(context.OperationId));
    }

    private AgentCliFailure AssertExceptionType(
        AgentWorkbenchOperationContext context, AgentRunInitializationResult result, string exceptionType)
    {
        var failure = AssertRecordedFailure(context, result);
        Assert.Contains(failure.Details, detail => detail.Label == "Exception type" && detail.Value == exceptionType);
        return failure;
    }

    private async Task WaitForStartAsync(Task<AgentRunInitializationResult> call)
    {
        var started = _starter.NextStartAsync();
        var first = await Task.WhenAny(started, call);
        Assert.Same(started, first);
    }

    private FakeProcess QueueReply(string stdout, int exitCode, string? stderr = null)
    {
        var process = new FakeProcess(Encoding.UTF8.GetBytes(stdout), stderr is null ? null : Encoding.UTF8.GetBytes(stderr))
        {
            ExitCode = exitCode
        };
        _starter.Processes.Enqueue(process);
        return process;
    }

    private static AgentInitializeRunRequest InvalidRequest(bool invalidRunId)
    {
        var request = InitializeRequest(invalidRunId ? Guid.Empty : null);
        return invalidRunId ? request : request with
        {
            Spec = request.Spec with
            {
                Commanders = [request.Spec.Commanders[0] with { CardId = Guid.Empty }],
            },
        };
    }

    private sealed class InitRunService(
        Func<AgentInitializeRunRequest, AgentWorkbenchOperationContext, CancellationToken,
            Task<AgentRunInitializationResult>> initialize) : IAgentRunService
    {
        public Task<AgentRunInitializationResult> InitializeAsync(AgentInitializeRunRequest request,
            AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default) =>
            initialize(request, context, cancellationToken);

        public Task<AgentWorkbenchResult<AgentRunSpecDraft>> DraftRunSpecAsync(AgentDraftRunSpecRequest request,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<AgentWorkbenchResult<AgentRunStatus>> GetStatusAsync(Guid runId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<AgentWorkbenchResult<IReadOnlyList<AgentRunSummary>>> ListRunsAsync(AgentRunListFilter filter,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<AgentWorkbenchResult<IReadOnlyList<AgentRunRevisionLineageEntry>>> GetRevisionHistoryAsync(
            Guid runId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<AgentWorkbenchResult<AgentRunOutcome>> GetOutcomeAsync(Guid runId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<AgentWorkbenchResult<AgentRunRevisionDetail>> GetRevisionAsync(Guid runId, Guid revisionId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class ThrowingRunner(Func<Exception> failure) : IAgentCliRunner
    {
        public int Calls { get; private set; }
        public CancellationToken Token { get; private set; }

        public Task<AgentCliRunResult> RunAsync(AgentCliInvocation invocation, CancellationToken cancellationToken = default)
        {
            Calls++;
            Token = cancellationToken;
            throw failure();
        }
    }

    private sealed class InitRunnerLogger : ILogger<AgentCliRunner>
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Warnings { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                Warnings.Enqueue(formatter(state, exception));
            }
        }
    }

    private static string SuccessReply(Guid runId) =>
        $$"""{"schemaVersion":1,"command":"init","ok":true,"runId":"{{runId}}"}""";
}
