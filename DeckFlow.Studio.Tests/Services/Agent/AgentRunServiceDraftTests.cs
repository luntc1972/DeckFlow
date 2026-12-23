using System.Text;
using System.Text.Json;
using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using static DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Exercises draft invocations, reply data and temporary file ownership.</summary>
public sealed class AgentRunServiceDraftTests : BunitContext
{
    private const string DeckUrl = "https://example.com/decks/123?view=full&sort=name";
    private const string CardId = "15dd924a-599f-4258-b7b1-10210feb5722";
    private const string Spec = """
        {
          "schemaVersion": 1,
          "mode": "Analyze",
          "commanders": [{ "cardId": "15dd924a-599f-4258-b7b1-10210feb5722", "slot": 1 }],
          "initialDeck": [{ "cardId": "15dd924a-599f-4258-b7b1-10210feb5722", "quantity": 1, "zone": "MainDeck" }],
          "knowledgeSource": "Local",
          "canonicalCards": {
            "15dd924a-599f-4258-b7b1-10210feb5722": { "name": "Sol Ring", "categories": ["Ramp"] }
          }
        }
        """;

    /// <summary>Checks the URL invocation and reads the draft entirely from its reply.</summary>
    [Fact]
    public async Task DraftRunSpecAsync_DeckUrl_ReturnsReplySpecAndRemovesOwnedOutputFolder()
    {
        var runner = new FakeAgentCliRunner();
        var reply = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.Enqueue(reply.Task);
        var service = Register(runner);

        var pending = service.DraftRunSpecAsync(UrlRequest());
        var invocation = Assert.Single(runner.Invocations);
        var output = invocation.Arguments[5];
        Assert.Equal(new[] { "tool", "draft-run-spec", "--deck", DeckUrl, "--output", output, "--include-spec" },
            invocation.Arguments.ToArray());
        Assert.Equal(AgentCliCallKind.ReadOnly, invocation.Kind);
        Assert.Equal(AgentCliEnvelopeFamily.Tool, invocation.Family);
        Assert.Equal(TimeSpan.FromSeconds(120), invocation.Timeout);
        Assert.Null(invocation.Stdin);
        var folder = AssertOwnedOutput(output);
        File.WriteAllText(output, "This file is not a run spec.");
        reply.SetResult(CliResult(AgentCliCompletion.Exited, 0, DraftReply(Spec)));

        var result = await pending;

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, result.Outcome);
        Assert.Equal(invocation.OperationId, result.OperationId);
        Assert.Equal(1, result.SchemaVersion);
        var draft = Assert.IsType<AgentRunSpecDraft>(result.Value);
        Assert.Equal(AgentMode.Analyze, draft.Spec.Mode);
        Assert.Equal(AgentProvider.Local, draft.Spec.KnowledgeSource);
        var cardId = Guid.Parse(CardId);
        Assert.Equal(cardId, Assert.Single(draft.Spec.Commanders).CardId);
        var quantity = Assert.Single(draft.Spec.InitialDeck);
        Assert.Equal(cardId, quantity.CardId);
        Assert.Equal(AgentZone.MainDeck, quantity.Zone);
        var card = draft.Spec.CanonicalCards[cardId];
        Assert.Equal("Sol Ring", card.Name);
        Assert.Equal("Ramp", Assert.Single(card.Categories!));
        Assert.Equal("Review the commander.", Assert.Single(draft.Warnings));
        Assert.Equal("Set goals.", Assert.Single(draft.OwnerSettings));
        Assert.False(Directory.Exists(folder));

        using var written = JsonDocument.Parse(AgentWorkbenchSpecJson.SerializeSpec(draft.Spec));
        Assert.Equal("Analyze", written.RootElement.GetProperty("mode").GetString());
        Assert.Equal("Ramp", written.RootElement.GetProperty("canonicalCards").GetProperty(CardId)
            .GetProperty("categories")[0].GetString());
    }

    /// <summary>Checks that pasted text reaches the CLI through standard input.</summary>
    [Fact]
    public async Task DraftRunSpecAsync_PastedDecklist_SendsUtf8ThroughStandardInput()
    {
        const string decklist = "1\tSol Ring\n1 太陽の指輪";
        var runner = new FakeAgentCliRunner();
        runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, DraftReply(Spec)));
        var service = Register(runner);

        var result = await service.DraftRunSpecAsync(new AgentDraftRunSpecRequest
        {
            SourceKind = AgentDraftDeckSourceKind.DecklistText,
            Source = decklist
        });

        Assert.Equal(AgentWorkbenchOutcome.Succeeded, result.Outcome);
        var invocation = Assert.Single(runner.Invocations);
        Assert.Equal("--deck", invocation.Arguments[2]);
        Assert.Equal("-", invocation.Arguments[3]);
        Assert.DoesNotContain(decklist, invocation.Arguments);
        Assert.Equal(decklist, Encoding.UTF8.GetString(Assert.IsType<byte[]>(invocation.Stdin)));
    }

    /// <summary>Checks that invalid deck URLs never reach the CLI.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("decks/123")]
    [InlineData("file:///deck.txt")]
    [InlineData("--include-spec")]
    public async Task DraftRunSpecAsync_InvalidUrl_ReturnsMalformedInputWithoutInvokingCli(string source)
    {
        var runner = new FakeAgentCliRunner();
        var service = Register(runner);

        var result = await service.DraftRunSpecAsync(UrlRequest() with { Source = source });

        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Empty(runner.Invocations);
        Assert.Throws<ArgumentException>(() => AgentCliCommands.DraftRunSpec(
            UrlRequest() with { Source = source },
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), "run-spec.json"), Guid.NewGuid(), AgentCliLimits.Default));
    }

    /// <summary>Checks that URL control characters are rejected before invocation.</summary>
    [Theory]
    [InlineData("\0")]
    [InlineData("\t")]
    [InlineData("\n")]
    [InlineData("\u0085")]
    public async Task DraftRunSpecAsync_UrlWithControlCharacter_ReturnsMalformedInput(string control)
    {
        var runner = new FakeAgentCliRunner();
        var service = Register(runner);

        var result = await service.DraftRunSpecAsync(UrlRequest() with { Source = DeckUrl + control });

        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Equal("Deck URL must not contain control characters.", result.Message);
        Assert.Empty(runner.Invocations);
    }

    /// <summary>Checks that folder creation failures are returned and journaled.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DraftRunSpecAsync_TempFolderCreationFails_RecordsExecutionFailure(bool accessDenied)
    {
        Exception folderException = accessDenied ? new UnauthorizedAccessException("private path") : new IOException("private path");
        Services.AddSingleton<Func<AgentCliTempFolder>>(() => throw folderException);
        var runner = new FakeAgentCliRunner();
        var service = Register(runner);

        var result = await service.DraftRunSpecAsync(UrlRequest());

        Assert.Empty(runner.Invocations);
        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.NotEqual(Guid.Empty, result.OperationId);
        Assert.Equal("Studio could not create a temporary folder for the run spec draft.", result.Message);
        var failure = Assert.IsType<AgentCliFailure>(Services.GetRequiredService<AgentCliFailureJournal>().Find(result.OperationId));
        Assert.Equal(result.OperationId, failure.CorrelationId);
        Assert.Equal(result.Message, failure.Sentence);
    }

    /// <summary>Checks that repeated drafts receive separately named temporary directories.</summary>
    [Fact]
    public async Task DraftRunSpecAsync_TwoDrafts_UseDistinctNonemptyGuidFolders()
    {
        var runner = new FakeAgentCliRunner();
        var reply = CliResult(AgentCliCompletion.Exited, 0, DraftReply(Spec));
        runner.Enqueue(reply);
        runner.Enqueue(reply);
        var service = Register(runner);

        await service.DraftRunSpecAsync(UrlRequest());
        await service.DraftRunSpecAsync(UrlRequest());

        Assert.Equal(2, runner.Invocations.Count);
        var folderIds = runner.Invocations.Select(invocation => Guid.ParseExact(
            System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(invocation.Arguments[5]))!, "N")).ToArray();
        Assert.All(folderIds, id => Assert.NotEqual(Guid.Empty, id));
        Assert.NotEqual(folderIds[0], folderIds[1]);
    }

    /// <summary>Checks that the draft directory is accessible only to its owner on Unix.</summary>
    [UnixFact]
    public void GetPath_UnixTempFolder_UsesOwnerOnlyPermissions()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var folder = new AgentCliTempFolder(TimeProvider.System, NullLogger.Instance);
        var path = System.IO.Path.GetDirectoryName(folder.GetPath("run-spec.json"))!;

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(path));
    }

    /// <summary>Checks that temporary file names cannot refer to a different directory.</summary>
    [Theory]
    [InlineData("child/file.json")]
    [InlineData(".")]
    [InlineData("..")]
    public void GetPath_NameWithSeparatorOrDotSegment_ThrowsArgumentException(string name)
    {
        using var folder = new AgentCliTempFolder(TimeProvider.System, NullLogger.Instance);

        Assert.Throws<ArgumentException>("fileName", () => folder.GetPath(name));
    }

    /// <summary>Checks the message for an older CLI that omits the draft payload.</summary>
    [Fact]
    public async Task DraftRunSpecAsync_MissingDataSpec_ReportsLikelyOlderCli()
    {
        var runner = new FakeAgentCliRunner();
        var cliResult = CliResult(AgentCliCompletion.Exited, 0, DraftReply(null));
        runner.Enqueue(cliResult);
        var service = Register(runner);

        var result = await service.DraftRunSpecAsync(UrlRequest());

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Equal($"The agent CLI reply has no data.spec. The CLI is probably older than this Studio. CLI: {cliResult.CliPath}.",
            result.Message);
    }

    /// <summary>Checks that an invalid UTF-16 escape in the reply is an unreadable draft.</summary>
    [Fact]
    public Task DraftRunSpecAsync_LoneSurrogateInOwnerSettings_ReturnsUnreadableDraft() =>
        AssertUnreadableDraft(DraftReply(Spec).Replace("Set goals.", """\uD800""", StringComparison.Ordinal));

    /// <summary>Checks the schema version supported by CLI initialization.</summary>
    [Fact]
    public Task DraftRunSpecAsync_UnsupportedSpecVersion_ReturnsUnreadableDraft() =>
        AssertUnreadableDraft(DraftReply(Spec.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 99", StringComparison.Ordinal)));

    /// <summary>Checks that the commander list cannot contain null entries.</summary>
    [Fact]
    public Task DraftRunSpecAsync_NullCommander_ReturnsUnreadableDraft() =>
        AssertUnreadableDraft(DraftReply(Spec.Replace("\"commanders\": [{", "\"commanders\": [null, {", StringComparison.Ordinal)));

    /// <summary>Checks that card lists cannot contain null entries.</summary>
    [Theory]
    [InlineData("\"initialDeck\": [{", "\"initialDeck\": [null, {")]
    [InlineData("\"initialDeck\":", "\"approvedPool\": [null], \"initialDeck\":")]
    [InlineData("\"initialDeck\":", "\"constraints\": { \"lockedCards\": [null] }, \"initialDeck\":")]
    [InlineData("\"initialDeck\":", "\"constraints\": { \"legalQuantityExceptions\": [null] }, \"initialDeck\":")]
    public Task DraftRunSpecAsync_NullCardListEntry_ReturnsUnreadableDraft(string original, string replacement) =>
        AssertUnreadableDraft(DraftReply(Spec.Replace(original, replacement, StringComparison.Ordinal)));

    /// <summary>Checks that a URL password is refused before invocation or diagnostics.</summary>
    [Fact]
    public async Task DraftRunSpecAsync_UrlWithPassword_RefusesBeforeCliStarts()
    {
        const string url = "https://bob:pw@example.com/decks/123";
        var runner = new FakeAgentCliRunner();
        using var logs = new CapturingLoggerProvider();
        Services.AddLogging(logging => logging.AddProvider(logs));
        var service = Register(runner);

        var result = await service.DraftRunSpecAsync(UrlRequest() with { Source = url });

        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Equal("Deck URL must not contain a password. Remove it and try again.", result.Message);
        Assert.Empty(runner.Invocations);
        Assert.Null(Services.GetRequiredService<AgentCliFailureJournal>().Find(result.OperationId));
        Assert.All(logs.Logger.Entries, entry =>
        {
            Assert.DoesNotContain("pw", entry.Message);
            Assert.DoesNotContain(url, entry.Message);
        });
    }

    /// <summary>Checks that a password URL pasted as decklist text is refused before the CLI can echo it.</summary>
    [Theory]
    [InlineData("https://bob:pw@archidekt.com/not-a-deck")]
    [InlineData("1 Sol Ring\nhttps://bob:pw@archidekt.com/x")]
    public async Task DraftRunSpecAsync_DecklistTextWithPasswordUrl_RefusesBeforeCliStarts(string source)
    {
        var runner = new FakeAgentCliRunner();
        runner.Enqueue(CliResult(AgentCliCompletion.Exited, 1) with { StderrTail = $"Could not load {source}." });
        using var logs = new CapturingLoggerProvider();
        Services.AddLogging(logging => logging.AddProvider(logs));
        var service = Register(runner);

        var result = await service.DraftRunSpecAsync(new AgentDraftRunSpecRequest
        {
            SourceKind = AgentDraftDeckSourceKind.DecklistText,
            Source = source
        });

        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, result.Outcome);
        Assert.Equal("Deck URL must not contain a password. Remove it and try again.", result.Message);
        Assert.Empty(runner.Invocations);
        Assert.Null(Services.GetRequiredService<AgentCliFailureJournal>().Find(result.OperationId));
        Assert.All(logs.Logger.Entries, entry => Assert.DoesNotContain("pw", entry.Message));
    }

    /// <summary>Checks that the CLI and failure warning receive the original username-only URL.</summary>
    [Fact]
    public async Task DraftRunSpecAsync_UrlWithUserNameOnly_PassesSourceUnchanged()
    {
        const string url = "https://bob@example.com/decks/123";
        var runner = new FakeAgentCliRunner();
        runner.Enqueue(CliResult(AgentCliCompletion.Exited, 1) with { StderrTail = $"Could not load {url}." });
        using var logs = new CapturingLoggerProvider();
        Services.AddLogging(logging => logging.AddProvider(logs));
        var service = Register(runner);

        await service.DraftRunSpecAsync(UrlRequest() with { Source = url });

        Assert.Equal(url, Assert.Single(runner.Invocations).Arguments[3]);
        var warning = Assert.Single(logs.Logger.Entries, entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("draft-run-spec failed:", StringComparison.Ordinal));
        Assert.Contains(url, warning.Message);
    }

    /// <summary>Checks failure outcomes, their journal records and file cleanup.</summary>
    [Theory]
    [InlineData("invalid-spec", AgentWorkbenchOutcome.ExecutionFailure, "The agent CLI reply did not contain a readable run spec.")]
    [InlineData("old-cli", AgentWorkbenchOutcome.ExecutionFailure, "The agent CLI and Studio do not match.")]
    [InlineData("missing-cli", AgentWorkbenchOutcome.ExecutionFailure, "The configured CLI could not be found.")]
    [InlineData("input", AgentWorkbenchOutcome.MalformedInput, null)]
    [InlineData("knowledge-unavailable", AgentWorkbenchOutcome.Rejected, null)]
    [InlineData("timeout", AgentWorkbenchOutcome.TimedOut, "The agent request timed out.")]
    public async Task DraftRunSpecAsync_FailedDraft_RecordsOutcomeAndRemovesOwnedOutputFolder(
        string scenario, AgentWorkbenchOutcome expected, string? message)
    {
        var runner = new FakeAgentCliRunner();
        var reply = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.Enqueue(reply.Task);
        using var logs = new CapturingLoggerProvider();
        Services.AddLogging(logging => logging.AddProvider(logs));
        var service = Register(runner);
        var pending = service.DraftRunSpecAsync(UrlRequest());
        var output = Assert.Single(runner.Invocations).Arguments[5];
        var folder = AssertOwnedOutput(output);
        File.WriteAllText(output, "partial");

        var cliResult = scenario switch
        {
            "timeout" => CliResult(AgentCliCompletion.TimedOut),
            "missing-cli" => CliResult(AgentCliCompletion.FailedToStart) with { StartProblem = message },
            "old-cli" => CliResult(AgentCliCompletion.Exited, 1) with { StderrTail = "Usage: draft-run-spec --deck <deck> --output <output>" },
            "invalid-spec" => CliResult(AgentCliCompletion.Exited, 0, DraftReply("{}")),
            _ => CliResult(AgentCliCompletion.Exited, 1,
                $$$"""{"schemaVersion":1,"tool":"draft-run-spec","ok":false,"error":{"code":"{{{scenario}}}"}}""")
        };
        reply.SetResult(cliResult);
        var result = await pending;

        Assert.Equal(expected, result.Outcome);
        if (message is not null)
        {
            Assert.Contains(message, result.Message);
        }

        if (scenario is "old-cli")
        {
            Assert.Contains(cliResult.CliPath, result.Message);
        }

        var journal = Services.GetRequiredService<AgentCliFailureJournal>();
        var failure = Assert.IsType<AgentCliFailure>(journal.Find(result.OperationId));
        Assert.Equal(result.Message, failure.Sentence);
        Assert.Contains(logs.Logger.Entries, entry => entry.Level == LogLevel.Warning &&
            entry.Message.Contains($"Agent CLI call {result.OperationId} draft-run-spec failed:", StringComparison.Ordinal));
        Assert.False(Directory.Exists(folder));
    }

    /// <summary>Checks that cancellation removes files created before the runner returns.</summary>
    [Fact]
    public async Task DraftRunSpecAsync_CallerCancels_ForwardsTokenAndRemovesOwnedOutputFolder()
    {
        var runner = new FakeAgentCliRunner();
        var reply = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.Enqueue(reply.Task);
        var recordingRunner = new TokenRecordingRunner(runner);
        var service = Register(recordingRunner);
        using var cancellation = new CancellationTokenSource();
        var pending = service.DraftRunSpecAsync(UrlRequest(), cancellation.Token);
        var output = Assert.Single(runner.Invocations).Arguments[5];
        var folder = AssertOwnedOutput(output);
        File.WriteAllText(output, "partial");

        cancellation.Cancel();
        reply.SetResult(CliResult(AgentCliCompletion.Exited, 0, DraftReply(Spec)));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(cancellation.Token, recordingRunner.CancellationToken);
        Assert.False(Directory.Exists(folder));
    }

    /// <summary>Checks nonblocking cleanup retries against Windows file-sharing rules.</summary>
    [WindowsTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DraftRunSpecAsync_CliHoldsOutputOpen_RetriesUntilUnlockedOrDeadline(bool unlockBeforeDeadline)
    {
        var clock = new ManualAgentTimeProvider();
        var logger = new CleanupLogger();
        Services.AddSingleton<TimeProvider>(clock);
        Services.AddSingleton<ILogger<AgentRunService>>(logger);
        var runner = new FakeAgentCliRunner();
        var reply = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.Enqueue(reply.Task);
        var service = Register(runner);
        var pending = service.DraftRunSpecAsync(UrlRequest());
        var output = Assert.Single(runner.Invocations).Arguments[5];
        var folder = AssertOwnedOutput(output);

        try
        {
            using var locked = File.Open(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            reply.SetResult(CliResult(AgentCliCompletion.Exited, 0, DraftReply(Spec)));

            Assert.Equal(AgentWorkbenchOutcome.Succeeded, (await pending).Outcome);
            Assert.True(Directory.Exists(folder));
            clock.Advance(TimeSpan.FromSeconds(29));
            Assert.True(Directory.Exists(folder));
            Assert.Equal(0, logger.Warnings);

            if (unlockBeforeDeadline)
            {
                locked.Dispose();
                clock.Advance(TimeSpan.FromSeconds(1));
                Assert.False(Directory.Exists(folder));
                Assert.Equal(0, logger.Warnings);
            }
            else
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                Assert.True(Directory.Exists(folder));
                Assert.Equal(1, logger.Warnings);
                locked.Dispose();
                clock.Advance(TimeSpan.FromSeconds(30));
                Assert.True(Directory.Exists(folder));
                Assert.Equal(1, logger.Warnings);
            }
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    /// <summary>Checks the budget format used by the CLI, including fractional duration.</summary>
    [Fact]
    public void SerializeBudget_FractionalDuration_WritesCliFieldsInMinutes()
    {
        var budget = new AgentBudget
        {
            Observations = 20,
            Proposals = 8,
            AcceptedRevisions = 3,
            Duration = TimeSpan.FromSeconds(90)
        };

        using var json = JsonDocument.Parse(AgentWorkbenchSpecJson.SerializeBudget(budget));

        Assert.Equal(20, json.RootElement.GetProperty("observations").GetInt32());
        Assert.Equal(8, json.RootElement.GetProperty("proposals").GetInt32());
        Assert.Equal(3, json.RootElement.GetProperty("acceptedRevisions").GetInt32());
        Assert.Equal(1.5, json.RootElement.GetProperty("durationMinutes").GetDouble());
    }

    private async Task AssertUnreadableDraft(string stdout)
    {
        var runner = new FakeAgentCliRunner();
        runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, stdout));
        var service = Register(runner);

        var result = await service.DraftRunSpecAsync(UrlRequest());

        Assert.Equal(AgentWorkbenchOutcome.ExecutionFailure, result.Outcome);
        Assert.Equal("The agent CLI reply did not contain a readable run spec.", result.Message);
    }

    private IAgentRunService Register(IAgentCliRunner runner)
    {
        Services.AddStoreBackedAgentWorkbench(System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        Services.AddSingleton<IAgentCliRunner>(runner);
        return Services.GetRequiredService<IAgentRunService>();
    }

    private static AgentDraftRunSpecRequest UrlRequest() => new()
    {
        SourceKind = AgentDraftDeckSourceKind.Url,
        Source = DeckUrl
    };

    private static string AssertOwnedOutput(string output)
    {
        Assert.True(System.IO.Path.IsPathFullyQualified(output));
        var folder = System.IO.Path.GetDirectoryName(output)!;
        Assert.True(Guid.TryParseExact(System.IO.Path.GetFileName(folder), "N", out var folderId));
        Assert.NotEqual(Guid.Empty, folderId);
        Assert.Equal(System.IO.Path.TrimEndingDirectorySeparator(
            System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "deckflow-studio-agent"))),
            System.IO.Path.GetDirectoryName(folder));
        Assert.True(Directory.Exists(folder));
        return folder;
    }

    private static string DraftReply(string? spec) => $$"""
        {
          "schemaVersion": 1,
          "tool": "draft-run-spec",
          "ok": true,
          "data": {
            "ownerSettings": ["Set goals."]{{(spec is null ? "" : $", \"spec\": {spec}")}}
          },
          "warnings": ["Review the commander."]
        }
        """;

    private sealed class TokenRecordingRunner(FakeAgentCliRunner runner) : IAgentCliRunner
    {
        public CancellationToken CancellationToken { get; private set; }

        public Task<AgentCliRunResult> RunAsync(AgentCliInvocation invocation, CancellationToken cancellationToken = default)
        {
            CancellationToken = cancellationToken;
            return runner.RunAsync(invocation, cancellationToken);
        }
    }

    private sealed class UnixFactAttribute : FactAttribute
    {
        public UnixFactAttribute()
        {
            if (OperatingSystem.IsWindows())
            {
                Skip = "Requires Unix file permissions.";
            }
        }
    }

    private sealed class WindowsTheoryAttribute : TheoryAttribute
    {
        public WindowsTheoryAttribute()
        {
            if (!OperatingSystem.IsWindows())
            {
                Skip = "Requires Windows delete-sharing semantics.";
            }
        }
    }

    private sealed class CleanupLogger : ILogger<AgentRunService>
    {
        public int Warnings { get; private set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings++;
            }
        }
    }
}
