using System.Text;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Verifies failure mapping, warning diagnostics and circuit history.</summary>
public sealed class AgentCliFailuresTests
{
    private static readonly AgentCliInvocation Invocation = new(
        ["status", "/home/cli/秘密", "api_key=arg-secret"], AgentCliCallKind.ReadOnly,
        AgentCliEnvelopeFamily.Agent, "status", null, Guid.NewGuid(), Encoding.UTF8.GetBytes("private-stdin"), null);

    private static readonly AgentCliRunResult Run = new(
        Invocation.OperationId, AgentCliCompletion.Exited, 6, [], false, "", TimeSpan.Zero, "/tmp/deckflow", null, null);

    private static readonly AgentCliMappedOutcome Outcome = new(AgentWorkbenchOutcome.ExecutionFailure, AgentErrorCode.StateMissing);

    /// <summary>Verifies Studio text is independent of CLI diagnostics.</summary>
    [Fact]
    public void Create_ValidEnvelope_ReturnsOrderedScrubbedDetails()
    {
        var failure = ParseFailure("""
            {"schemaVersion":1,"command":"status","ok":false,"error":{"code":"StateMissing","message":"See /tmp/private token: abc"},"warnings":["See /home/user/warning"]}
            """);

        Assert.Equal("The saved agent run state is missing.", failure.Sentence);
        Assert.Equal("StateMissing", failure.CliErrorCode);
        Assert.Equal(Invocation.OperationId, failure.CorrelationId);
        Assert.Collection(failure.Details,
            detail => Assert.Equal(new AgentCliFailureDetail("Command", "status"), detail),
            detail => Assert.Equal(new AgentCliFailureDetail("Completion", "Exited"), detail),
            detail => Assert.Equal(new AgentCliFailureDetail("Exit code", "6"), detail),
            detail => Assert.Equal(new AgentCliFailureDetail("Schema version", "1"), detail),
            detail => Assert.Equal(new AgentCliFailureDetail("Error code", "StateMissing"), detail),
            detail => Assert.Equal(new AgentCliFailureDetail("Message", "See <path>"), detail),
            detail => Assert.Equal(new AgentCliFailureDetail("Warnings", "See <path>"), detail));
    }

    /// <summary>Verifies CLI text duplicating the sentence is omitted from details.</summary>
    [Fact]
    public void Create_MessageDuplicatesSentence_OmitsMessage()
    {
        var failure = ParseFailure("""
            {"schemaVersion":1,"command":"status","error":{"message":"The saved agent run state is missing."}}
            """);

        Assert.Empty(Assert.Single(failure.Details, detail => detail.Label == "Message").Value);
    }

    /// <summary>Verifies empty and missing CLI messages do not affect a valid code.</summary>
    [Theory]
    [InlineData("""{"code":"StateMissing","message":""}""")]
    [InlineData("""{"code":"StateMissing"}""")]
    public void Create_EmptyMessageAndStderrWithValidCode_KeepsCode(string error)
    {
        var failure = ParseFailure($$"""{"schemaVersion":1,"command":"status","error":{{error}} }""");

        Assert.Equal("StateMissing", failure.CliErrorCode);
        Assert.False(string.IsNullOrWhiteSpace(failure.Sentence));
        Assert.Equal(Invocation.OperationId, failure.CorrelationId);
    }

    /// <summary>Verifies a missing code is reported without requiring any CLI message.</summary>
    [Fact]
    public void Create_EmptyMessageAndStderrWithoutCode_ReportsNone()
    {
        var failure = ParseFailure("""{"schemaVersion":1,"command":"status","error":{"message":""}}""");

        Assert.Equal("none", failure.CliErrorCode);
        Assert.False(string.IsNullOrWhiteSpace(failure.Sentence));
        Assert.Equal(Invocation.OperationId, failure.CorrelationId);
    }

    /// <summary>Verifies the error code must match the entire allowed format.</summary>
    [Theory]
    [InlineData("2bad", "none")]
    [InlineData("State_Missing", "none")]
    [InlineData("StateMissing\n", "none")]
    [InlineData("A123456789012345678901234567890123456789012345678901234567890123", "A123456789012345678901234567890123456789012345678901234567890123")]
    [InlineData("A1234567890123456789012345678901234567890123456789012345678901234", "none")]
    [InlineData("state-2", "state-2")]
    public void CliErrorCodeOf_EnvelopeCode_EnforcesAllowedFormat(string code, string expected)
    {
        var error = System.Text.Json.JsonSerializer.Serialize(new { code });
        var failure = ParseFailure($$"""{"schemaVersion":1,"command":"status","error":{{error}} }""");

        Assert.Equal(expected, failure.CliErrorCode);
    }

    /// <summary>Verifies a JSON null schema reaches the Studio sentence as none.</summary>
    [Fact]
    public void Create_NullSchemaVersion_SentenceNamesReceivedNone()
    {
        var failure = ParseFailure("""{"schemaVersion":null,"command":"status"}""");

        Assert.Equal("The agent CLI and Studio do not match. Studio expected envelope schema version 1 and received none. CLI: /tmp/deckflow.",
            failure.Sentence);
    }

    /// <summary>Verifies that a path in the received schema version is scrubbed in the failure sentence.</summary>
    [Fact]
    public void Create_SchemaVersionContainingPath_SentenceRedactsPath()
    {
        var failure = ParseFailure("""{"schemaVersion":"/home/jane/x","command":"status"}""");

        Assert.Contains("received \"<path>. CLI: /tmp/deckflow.", failure.Sentence);
        Assert.DoesNotContain("/home/jane/x", failure.Sentence);
    }

    [Fact]
    public void Create_SchemaVersionEchoesKeyFile_RedactsSentenceAndDetails()
    {
        var invocation = Invocation with { ApiKeyFile = "zebra-dir/home/key" };
        var run = Run with
        {
            Stdout = Encoding.UTF8.GetBytes(
                """{"schemaVersion":"zebra-dir/home/key /home/x","command":"status"}""")
        };
        var parse = AgentCliEnvelopeParser.Parse(run, invocation);

        var failure = AgentCliFailures.Create(invocation, run, parse, Outcome, null);

        Assert.Contains("""received "<redacted>.""", failure.Sentence);
        Assert.Contains(new AgentCliFailureDetail("Schema version", "\"<redacted>"), failure.Details);
        Assert.All(failure.Details, detail => Assert.DoesNotContain("zebra-dir", detail.Value));
    }

    [Fact]
    public void Create_SchemaVersionTruncatesKeyFile_SuppressesFragment()
    {
        var invocation = Invocation with { ApiKeyFile = "zebra-dir/home/long-category-credentials.txt" };
        var run = Run with
        {
            Stdout = Encoding.UTF8.GetBytes(
                """{"schemaVersion":"zebra-dir/home/long-category-credentials.txt","command":"status"}""")
        };
        var parse = AgentCliEnvelopeParser.Parse(run, invocation);

        var failure = AgentCliFailures.Create(invocation, run, parse, Outcome, null);

        Assert.Contains("received <redacted>.", failure.Sentence);
        Assert.Contains(new AgentCliFailureDetail("Schema version", "<redacted>"), failure.Details);
    }

    [Fact]
    public void Create_StartProblemEchoesKeyFile_RedactsSentence()
    {
        const string keyFile = "zebra-creds.txt";
        var invocation = Invocation with { ApiKeyFile = keyFile };
        var run = Run with
        {
            Completion = AgentCliCompletion.FailedToStart,
            StartProblem = $"Could not start with {keyFile}."
        };
        var parse = new AgentCliEnvelopeParseResult(null, AgentCliEnvelopeProblem.FailedToStart, null);

        var failure = AgentCliFailures.Create(invocation, run, parse, Outcome, null);

        Assert.Equal("Could not start with <redacted>.", failure.Sentence);
        Assert.All(failure.Details, detail => Assert.DoesNotContain(keyFile, detail.Value));
    }

    [Fact]
    public void CliErrorCodeOf_CodeEqualsTrimmedKeyFile_ReturnsNone()
    {
        var run = Run with
        {
            Stdout = Encoding.UTF8.GetBytes(
                """{"schemaVersion":1,"command":"status","ok":false,"error":{"code":"zebra-creds"}}""")
        };
        var parse = AgentCliEnvelopeParser.Parse(run, Invocation);

        Assert.Equal("zebra-creds", AgentCliFailures.CliErrorCodeOf(parse, Invocation));
        Assert.Equal("none", AgentCliFailures.CliErrorCodeOf(parse, Invocation with { ApiKeyFile = " zebra-creds " }));
    }

    /// <summary>Verifies completion and protocol problems receive the corresponding Studio sentence.</summary>
    [Theory]
    [InlineData(nameof(AgentCliCompletion.FailedToStart), nameof(AgentCliEnvelopeProblem.FailedToStart), "The selected CLI could not start.")]
    [InlineData(nameof(AgentCliCompletion.TimedOut), nameof(AgentCliEnvelopeProblem.TimedOut), "The agent request timed out.")]
    [InlineData(nameof(AgentCliCompletion.StillRunning), nameof(AgentCliEnvelopeProblem.StillRunning), "The agent operation is still running.")]
    [InlineData(nameof(AgentCliCompletion.AlreadyRunning), nameof(AgentCliEnvelopeProblem.AlreadyRunning), "An agent operation is already running for this run.")]
    [InlineData(nameof(AgentCliCompletion.Exited), nameof(AgentCliEnvelopeProblem.NoOutput), "The agent CLI and Studio do not match.")]
    [InlineData(nameof(AgentCliCompletion.Exited), nameof(AgentCliEnvelopeProblem.NotJson), "The agent CLI and Studio do not match.")]
    [InlineData(nameof(AgentCliCompletion.Exited), nameof(AgentCliEnvelopeProblem.UnsupportedSchemaVersion), "The agent CLI and Studio do not match.")]
    [InlineData(nameof(AgentCliCompletion.Exited), nameof(AgentCliEnvelopeProblem.Truncated), "The agent CLI response was too large to read.")]
    [InlineData(nameof(AgentCliCompletion.Exited), nameof(AgentCliEnvelopeProblem.WrongCommand), "The agent CLI answered a different request; nothing was assumed.")]
    [InlineData(nameof(AgentCliCompletion.Exited), nameof(AgentCliEnvelopeProblem.WrongRunId), "The agent CLI answered a different request; nothing was assumed.")]
    [InlineData(nameof(AgentCliCompletion.Exited), nameof(AgentCliEnvelopeProblem.UsageResponse), "The agent CLI answered a different request; nothing was assumed.")]
    public void Create_CompletionOrParseProblem_SelectsStudioSentence(string completion, string problem, string expected)
    {
        var run = Run with
        {
            Completion = Enum.Parse<AgentCliCompletion>(completion),
            StartProblem = "The selected CLI could not start."
        };
        var parse = new AgentCliEnvelopeParseResult(null, Enum.Parse<AgentCliEnvelopeProblem>(problem), null);

        Assert.StartsWith(expected, AgentCliFailures.Create(Invocation, run, parse, Outcome, null).Sentence);
    }

    /// <summary>Verifies the warning contains only scrubbed call diagnostics.</summary>
    [Theory]
    [InlineData(@"at C:\Data\Runs password=stderr-secret", "at <path>")]
    [InlineData("--agent.api-key FAKE1", "--agent.api-key <redacted>")]
    public void Log_ObservedFailure_WritesOneScrubbedWarning(string stderrTail, string expectedStderr)
    {
        var provider = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(provider));
        var log = new AgentCliFailureLog(factory.CreateLogger<AgentCliFailureLog>());
        var failure = ParseFailure("""{"schemaVersion":1,"command":"status","error":{"code":"StateMissing"}}""");
        var run = Run with { StderrTail = stderrTail };

        log.Log(Invocation, run, failure, "c:/data/runs");

        var entry = Assert.Single(provider.Logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal($"Agent CLI call {Invocation.OperationId} status failed: completion Exited, exit 6, code StateMissing, arguments status <path> api_key=<redacted>, stderr {expectedStderr}",
            entry.Message);
    }

    /// <summary>Verifies path arguments use their full argument boundaries in the warning.</summary>
    [Fact]
    public void Log_PathArgumentsWithSpaces_ScrubsWholePaths()
    {
        var provider = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(provider));
        var log = new AgentCliFailureLog(factory.CreateLogger<AgentCliFailureLog>());
        var failure = ParseFailure("""{"schemaVersion":1,"command":"status","error":{"code":"StateMissing"}}""");
        var invocation = Invocation with
        {
            Arguments = ["status", @"C:\My Decks\my deck.txt", @"--option=C:\My Decks\my deck.txt",
                @"C:\runs\my deck.txt", @"C:\runs2\x", "Bearer", "abc", "--verbose"],
        };

        log.Log(invocation, Run, failure, @"C:\runs");

        var entry = Assert.Single(provider.Logger.Entries);
        Assert.Contains(@"arguments status <path> --option=<path> <run root> <path> Bearer <redacted>, stderr", entry.Message);
    }

    [Fact]
    public void WriteWarning_ArgumentEchoesKeyFile_RedactsArgument()
    {
        const string keyFile = @"zebra-dir\Users\creds.txt";
        using var provider = new CapturingLoggerProvider();
        var invocation = Invocation with
        {
            Arguments = ["status", "--file=zebra-dir/Users/creds.txt"],
            ApiKeyFile = keyFile
        };

        AgentCliFailureLog.WriteWarning(provider.Logger, invocation, Run.Completion, Run.ExitCode, "none", "", null);

        Assert.Contains("arguments status --file=<redacted>, stderr", Assert.Single(provider.Logger.Entries).Message);
    }

    [Fact]
    public void WriteWarning_ExpectedCommandEchoesKeyFile_RedactsCommand()
    {
        const string keyFile = "zebra-dir/home/creds.txt";
        using var provider = new CapturingLoggerProvider();
        var invocation = Invocation with
        {
            ExpectedCommand = keyFile,
            ApiKeyFile = keyFile
        };

        AgentCliFailureLog.WriteWarning(provider.Logger, invocation, Run.Completion, Run.ExitCode, "none", "", null);

        Assert.Contains($"call {Invocation.OperationId} <redacted> failed", Assert.Single(provider.Logger.Entries).Message);
    }

    /// <summary>Verifies separated secret values and all later arguments are dropped.</summary>
    [Theory]
    [InlineData("--client-secret", "--client-secret <redacted>")]
    [InlineData("HTTP_AUTHORIZATION:", "HTTP_AUTHORIZATION:<redacted> <redacted>")]
    [InlineData("Bearer", "Bearer <redacted>")]
    [InlineData("password=\"\\", "password=<redacted> <redacted>")]
    [InlineData("x --password", "x --password <redacted>")]
    [InlineData("--Agent:ApiKey", "--Agent:ApiKey <redacted>")]
    [InlineData("\"password\"", "\"password\" <redacted>")]
    [InlineData("got Bearer", "got Bearer <redacted>")]
    [InlineData("/home/jane --password", "<path> <redacted>")]
    public void WriteWarning_SecretWithoutInlineValue_RedactsRemainingArguments(string marker, string expected)
    {
        var provider = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(provider));
        var invocation = Invocation with { Arguments = ["status", marker, "FAKE1", "--verbose"] };

        AgentCliFailureLog.WriteWarning(factory.CreateLogger<AgentCliFailureLog>(), invocation, Run.Completion,
            Run.ExitCode, "StateMissing", "", null);

        Assert.Equal($"Agent CLI call {Invocation.OperationId} status failed: completion Exited, exit 6, code StateMissing, arguments status {expected}, stderr ",
            Assert.Single(provider.Logger.Entries).Message);
    }

    /// <summary>Verifies argument whitespace is flattened before matching inline secrets.</summary>
    [Theory]
    [InlineData("--api-key\nFAKE1")]
    [InlineData("--api-key\rFAKE1")]
    [InlineData("--api-key\r\nFAKE1")]
    [InlineData("--api-key\tFAKE1")]
    public void WriteWarning_InlineSecretAfterWhitespace_RedactsValue(string argument)
    {
        var provider = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(provider));
        var invocation = Invocation with { Arguments = [argument] };

        AgentCliFailureLog.WriteWarning(factory.CreateLogger<AgentCliFailureLog>(), invocation, Run.Completion,
            Run.ExitCode, "StateMissing", "", null);

        var message = Assert.Single(provider.Logger.Entries).Message;
        Assert.Contains("arguments --api-key <redacted>, stderr ", message);
        Assert.DoesNotContain("FAKE1", message);
    }

    /// <summary>Verifies a spaced password assignment redacts the value in the next argument.</summary>
    [Fact]
    public void WriteWarning_PasswordAssignmentWithSeparateValue_OmitsSecret()
    {
        var provider = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(provider));
        var invocation = Invocation with { Arguments = ["password = ", "FAKE1"] };

        AgentCliFailureLog.WriteWarning(factory.CreateLogger<AgentCliFailureLog>(), invocation, Run.Completion,
            Run.ExitCode, "StateMissing", "", null);

        var message = Assert.Single(provider.Logger.Entries).Message;
        Assert.Contains("<redacted>", message);
        Assert.DoesNotContain("FAKE1", message);
    }

    /// <summary>Verifies the configured run root is removed from logged standard error.</summary>
    [Fact]
    public void WriteWarning_RunRootInStderr_RedactsRunRoot()
    {
        const string runRoot = "D-data/jane";
        var provider = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(provider));

        AgentCliFailureLog.WriteWarning(factory.CreateLogger<AgentCliFailureLog>(), Invocation, Run.Completion,
            Run.ExitCode, "StateMissing", $"Cannot read {runRoot}/state.json", runRoot);

        var message = Assert.Single(provider.Logger.Entries).Message;
        Assert.Contains("stderr Cannot read <run root>", message);
        Assert.DoesNotContain(runRoot, message);
    }

    /// <summary>Verifies the join stays on one line and applies its own length cap.</summary>
    [Fact]
    public void WriteWarning_LongMultilineArguments_FlattensAndCapsJoinedText()
    {
        var provider = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(provider));
        var invocation = Invocation with
        {
            Arguments = ["status\r\nnext\tpart", "got result", "ordinary", "token=inline-value", new string('x', 490)]
        };
        const string prefix = "status next part got result ordinary token=<redacted> ";

        AgentCliFailureLog.WriteWarning(factory.CreateLogger<AgentCliFailureLog>(), invocation, Run.Completion,
            Run.ExitCode, "StateMissing", "", null);

        var expected = prefix + new string('x', 499 - prefix.Length) + "…";
        Assert.Equal($"Agent CLI call {Invocation.OperationId} status failed: completion Exited, exit 6, code StateMissing, arguments {expected}, stderr ",
            Assert.Single(provider.Logger.Entries).Message);
    }

    /// <summary>Verifies only the 32 newest failures remain in the journal.</summary>
    [Fact]
    public void Record_JournalExceedsCapacity_EvictsOldestFailure()
    {
        var journal = new AgentCliFailureJournal();
        var failures = Enumerable.Range(0, 33)
            .Select(_ => new AgentCliFailure("The request failed.", "none", Guid.NewGuid(), []))
            .ToArray();
        foreach (var failure in failures)
        {
            journal.Record(failure);
        }

        Assert.Null(journal.Find(failures[0].CorrelationId));
        foreach (var failure in failures.Skip(1))
        {
            Assert.Same(failure, journal.Find(failure.CorrelationId));
        }
    }

    [Theory]
    [InlineData("unresolved-cards", "Some card names were not recognised.")]
    [InlineData("invalid-deck", "The deck needs one or two commanders. If you pasted a deck list, put them under a Commander heading.")]
    [InlineData("tool-error", "The agent could not complete this request.")]
    public void Create_DraftFailure_UsesStudioSentenceAndScrubsCliMessage(string code, string sentence)
    {
        var failure = CreateDraftFailure($$"""
            {"code":"{{code}}","message":"See /home/owner/private-deck"}
            """);

        Assert.Equal(sentence, failure.Sentence);
        Assert.Equal(code, failure.CliErrorCode);
        Assert.Contains(new AgentCliFailureDetail("Message", "See <path>"), failure.Details);
    }

    [Fact]
    public void Create_DraftToolErrorWithUnresolvedCards_OmitsNames()
    {
        var failure = CreateDraftFailure("""
            {"code":"tool-error","message":"Draft failed.","unresolvedCards":["Sol Rign"]}
            """);

        Assert.Equal("tool-error", failure.CliErrorCode);
        Assert.Empty(failure.UnresolvedCards);
    }

    /// <summary>Verifies observed failures collapse owner arguments and redact stderr.</summary>
    [Fact]
    public void Log_InvocationWithOwnerText_RedactsTextAndStderr()
    {
        const string reason = "Préserver \"glass harbor\"\nSecond distinctive line";
        using var provider = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(provider));
        var log = new AgentCliFailureLog(factory.CreateLogger<AgentCliFailureLog>());
        var invocation = Invocation with { Arguments = ["agent", "status", "--", reason, "--", "Another owner argument"] };
        var run = Run with { StderrTail = $"Rejected: {reason}" };
        var failure = ParseFailure("""{"schemaVersion":1,"command":"status","error":{"code":"StateMissing"}}""");

        log.Log(invocation, run, failure, null);

        Assert.Equal(
            $"Agent CLI call {Invocation.OperationId} status failed: completion Exited, exit 6, code StateMissing, arguments agent status -- <redacted>, stderr <redacted>",
            Assert.Single(provider.Logger.Entries).Message);
    }

    /// <summary>Verifies failure details omit CLI diagnostics that echo the owner reason.</summary>
    [Fact]
    public void Create_InvocationWithOwnerText_LeavesOutMessageAndWarnings()
    {
        const string reason = "Glass harbor decision";
        var failure = ParseOwnerFailure(
            $$"""{"schemaVersion":1,"command":"status","ok":false,"error":{"code":"StateMissing","message":"Rejected: {{reason}}"},"warnings":["Warning: {{reason}}"]}""",
            reason, exitCode: 4);

        Assert.Equal("The saved agent run state is missing.", failure.Sentence);
        Assert.Collection(failure.Details,
            detail => Assert.Equal(new AgentCliFailureDetail("Command", "status"), detail),
            detail => Assert.Equal(new AgentCliFailureDetail("Completion", "Exited"), detail),
            detail => Assert.Equal(new AgentCliFailureDetail("Exit code", "4"), detail),
            detail => Assert.Equal(new AgentCliFailureDetail("Schema version", "1"), detail),
            detail => Assert.Equal(new AgentCliFailureDetail("Error code", "StateMissing"), detail),
            detail => Assert.Equal(new AgentCliFailureDetail("Message", ""), detail),
            detail => Assert.Equal(new AgentCliFailureDetail("Warnings", ""), detail));
    }

    /// <summary>Verifies invocations without owner text retain ordinary CLI diagnostics.</summary>
    [Fact]
    public void Create_InvocationWithoutOwnerText_KeepsMessageAndWarnings()
    {
        var failure = ParseFailure("""
            {"schemaVersion":1,"command":"status","ok":false,"error":{"code":"StateMissing","message":"State lookup failed"},"warnings":["First warning","Second warning"]}
            """);

        Assert.Equal("State lookup failed", Assert.Single(failure.Details, detail => detail.Label == "Message").Value);
        Assert.Equal("First warning\nSecond warning", Assert.Single(failure.Details, detail => detail.Label == "Warnings").Value);
    }

    /// <summary>Verifies a received unsupported schema is redacted and a missing schema still reports none.</summary>
    [Theory]
    [InlineData("""{"schemaVersion":"Glass harbor decision with more text","command":"status"}""", "<redacted>")]
    [InlineData("""{"command":"status"}""", "none")]
    public void Create_OwnerTextRepeatedAsSchemaVersion_IsRedacted(string json, string expected)
    {
        var failure = ParseOwnerFailure(json, "Glass harbor decision with more text");

        Assert.Equal(
            $"The agent CLI and Studio do not match. Studio expected envelope schema version 1 and received {expected}. CLI: /tmp/deckflow.",
            failure.Sentence);
        Assert.Equal(expected, Assert.Single(failure.Details, detail => detail.Label == "Schema version").Value);
    }

    /// <summary>Verifies only exact known CLI codes survive for calls carrying owner text.</summary>
    [Theory]
    [InlineData("GlassHarbor", "none")]
    [InlineData("19", "none")]
    [InlineData("staleRevision", "none")]
    [InlineData("StaleRevision", "StaleRevision")]
    [InlineData("MalformedInput", "MalformedInput")]
    [InlineData("ExecutionFailure", "ExecutionFailure")]
    public void Create_OwnerTextRepeatedAsErrorCode_IsNone(string code, string expected)
    {
        var failure = ParseOwnerFailure(
            $$"""{"schemaVersion":1,"command":"status","ok":false,"error":{"code":"{{code}}"} }""", code);

        Assert.Equal(expected, failure.CliErrorCode);
        Assert.Equal(expected, Assert.Single(failure.Details, detail => detail.Label == "Error code").Value);
    }

    /// <summary>Verifies failure records omit unresolved card names for calls carrying owner text.</summary>
    [Fact]
    public void Create_OwnerTextRepeatedAsUnresolvedCards_IsLeftOut()
    {
        const string reason = "Glass harbor decision";
        var failure = ParseOwnerFailure(
            $$"""{"schemaVersion":1,"command":"status","ok":false,"error":{"code":"UnresolvedCards","unresolvedCards":["{{reason}}"]} }""",
            reason, exitCode: 4);

        Assert.Equal("Some card names were not recognised.", failure.Sentence);
        Assert.Equal("UnresolvedCards", failure.CliErrorCode);
        Assert.Equal("4", Assert.Single(failure.Details, detail => detail.Label == "Exit code").Value);
        Assert.Empty(failure.UnresolvedCards);
    }

    private static AgentCliFailure ParseOwnerFailure(string json, string reason, int exitCode = 6)
    {
        var invocation = Invocation with { Arguments = [.. Invocation.Arguments, "--", reason] };
        var run = Run with { Stdout = Encoding.UTF8.GetBytes(json), ExitCode = exitCode };
        var parse = AgentCliEnvelopeParser.Parse(run, invocation);
        return AgentCliFailures.Create(invocation, run, parse, AgentCliOutcomeMapper.Map(parse, run.ExitCode), null);
    }

    internal static AgentCliFailure CreateDraftFailure(string error)
    {
        var invocation = Invocation with
        {
            Arguments = ["tool", "draft-run-spec"],
            Family = AgentCliEnvelopeFamily.Tool,
            ExpectedCommand = "draft-run-spec",
            Stdin = null
        };
        var json = $$"""{"schemaVersion":1,"tool":"draft-run-spec","ok":false,"knowledgeSource":"local","enabledFlags":[],"data":null,"packet":null,"warnings":[],"error":{{error}} }""";
        var run = Run with { ExitCode = 4, Stdout = Encoding.UTF8.GetBytes(json) };
        var parse = AgentCliEnvelopeParser.Parse(run, invocation);
        return AgentCliFailures.Create(invocation, run, parse, AgentCliOutcomeMapper.Map(parse, run.ExitCode), null);
    }

    private static AgentCliFailure ParseFailure(string json)
    {
        var run = Run with { Stdout = Encoding.UTF8.GetBytes(json) };
        return AgentCliFailures.Create(Invocation, run, AgentCliEnvelopeParser.Parse(run, Invocation), Outcome, null);
    }
}
