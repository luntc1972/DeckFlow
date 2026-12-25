using System.Text;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.Services.Agent;

public sealed class AgentCliEnvelopeParserTests
{
    private const string RunId = "bdb48af1-599e-4966-b203-96acc82c90bb";
    private const string ValidAgentJson = """
        {"schemaVersion":1,"command":"status","ok":true,"runId":"bdb48af1-599e-4966-b203-96acc82c90bb",
         "previewId":"preview-1","data":{"mode":"tune"},"status":{"state":"Active"},"error":null}
        """;

    [Theory]
    [InlineData("TimedOut")]
    [InlineData("StillRunning")]
    [InlineData("AlreadyRunning")]
    [InlineData("FailedToStart")]
    public void Parse_IncompleteInvocation_ReportsCompletionProblem(string completion)
    {
        var parsed = Parse(ValidAgentJson, completion: Enum.Parse<AgentCliCompletion>(completion), truncated: true);

        AssertProblem(Enum.Parse<AgentCliEnvelopeProblem>(completion), parsed);
    }

    [Fact]
    public void Parse_TruncatedOutput_ReportsTruncated()
    {
        AssertProblem(AgentCliEnvelopeProblem.Truncated, Parse("", truncated: true));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \r\n\t")]
    public void Parse_EmptyOrWhitespaceOutput_ReportsNoOutputWithReceivedNone(string json)
    {
        var parsed = Parse(json);

        AssertProblem(AgentCliEnvelopeProblem.NoOutput, parsed);
        Assert.Equal("none", parsed.ReceivedSchemaVersion);
    }

    [Theory]
    [InlineData("not JSON")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"schemaVersion":1,"schemaVersion":1}""")]
    [InlineData("""{"schemaVersion":1,"error":{"code":"one","code":"two"}}""")]
    public void Parse_InvalidJsonEnvelope_ReportsNotJson(string json)
    {
        AssertProblem(AgentCliEnvelopeProblem.NotJson, Parse(json));
    }

    [Fact]
    public void Parse_MissingSchemaVersion_ReportsMissingWithReceivedNone()
    {
        var parsed = Parse("""{"command":"other"}""");

        AssertProblem(AgentCliEnvelopeProblem.MissingSchemaVersion, parsed);
        Assert.Equal("none", parsed.ReceivedSchemaVersion);
    }

    [Fact]
    public void Parse_NullSchemaVersion_ReportsMissingWithReceivedNone()
    {
        var parsed = Parse("""{"schemaVersion":null}""");

        AssertProblem(AgentCliEnvelopeProblem.MissingSchemaVersion, parsed);
        Assert.Equal("none", parsed.ReceivedSchemaVersion);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("2")]
    [InlineData("1.5")]
    [InlineData("\"1\"")]
    [InlineData("\"abcdefghijklmnopqrstuvwxyz0123456789\"")]
    public void Parse_UnsupportedSchemaVersion_ReportsBoundedRawVersion(string version)
    {
        var parsed = Parse($$"""{"schemaVersion":{{version}},"command":"other"}""");

        AssertProblem(AgentCliEnvelopeProblem.UnsupportedSchemaVersion, parsed);
        Assert.Equal(version[..Math.Min(version.Length, 32)], parsed.ReceivedSchemaVersion);
    }

    [Fact]
    public void Parse_SupportedAgentSchemaWithBomAndNewline_ReturnsEnvelopeWithClonedPayload()
    {
        var parsed = Parse("\uFEFF" + ValidAgentJson + "\n");

        Assert.Equal(AgentCliEnvelopeProblem.None, parsed.Problem);
        var envelope = Assert.IsType<AgentCliEnvelope>(parsed.Envelope);
        Assert.Equal(AgentCliEnvelopeFamily.Agent, envelope.Family);
        Assert.Equal(1, envelope.SchemaVersion);
        Assert.Equal("status", envelope.Command);
        Assert.True(envelope.Ok);
        Assert.Equal<Guid?>(Guid.Parse(RunId), envelope.RunId);
        Assert.Equal("preview-1", envelope.PreviewId);
        Assert.Equal("tune", envelope.Data?.GetProperty("mode").GetString());
        Assert.Equal("Active", envelope.Status?.GetProperty("state").GetString());
        Assert.Null(envelope.ErrorCode);
        Assert.Empty(envelope.Warnings);
    }

    [Theory]
    [InlineData("""{"schemaVersion":1,"command":"Status","runId":"wrong"}""")]
    [InlineData("""{"schemaVersion":1,"tool":"status"}""")]
    public void Parse_WrongAgentCommand_ReportsWrongCommand(string json)
    {
        AssertProblem(AgentCliEnvelopeProblem.WrongCommand, Parse(json));
    }

    [Theory]
    [InlineData("""{"schemaVersion":1,"command":"status","runId":"69cce57e-6166-467b-aa5e-4baa4c567fc9"}""")]
    [InlineData("""{"schemaVersion":1,"command":"status","runId":"wrong"}""")]
    [InlineData("""{"schemaVersion":1,"command":"status"}""")]
    public void Parse_WrongAgentRunId_ReportsWrongRunId(string json)
    {
        AssertProblem(AgentCliEnvelopeProblem.WrongRunId, Parse(json));
    }

    [Fact]
    public void Parse_AgentUsageBody_ReportsUsageResponse()
    {
        const string json = """
            {"schemaVersion":1,"command":"reject","ok":true,"runId":null,"data":{"usage":"Use agent reject"}}
            """;

        AssertProblem(AgentCliEnvelopeProblem.UsageResponse, Parse(json, expectedCommand: "reject"));
    }

    [Theory]
    [InlineData("""{"schemaVersion":1,"tool":"other"}""")]
    [InlineData("""{"schemaVersion":1,"command":"draft-run-spec"}""")]
    public void Parse_WrongToolName_ReportsWrongCommand(string json)
    {
        AssertProblem(AgentCliEnvelopeProblem.WrongCommand,
            Parse(json, AgentCliEnvelopeFamily.Tool, "draft-run-spec"));
    }

    [Fact]
    public void Parse_SupportedToolSchema_ReturnsErrorAndWarnings()
    {
        const string json = """
            {"schemaVersion":1,"tool":"draft-run-spec","ok":false,"knowledgeSource":"local",
             "enabledFlags":[],"data":null,"packet":null,"warnings":["Using cached knowledge"],
             "error":{"code":"knowledge-unavailable","message":"Knowledge unavailable."}}
            """;

        var parsed = Parse(json, AgentCliEnvelopeFamily.Tool, "draft-run-spec");

        Assert.Equal(AgentCliEnvelopeProblem.None, parsed.Problem);
        var envelope = Assert.IsType<AgentCliEnvelope>(parsed.Envelope);
        Assert.Equal(AgentCliEnvelopeFamily.Tool, envelope.Family);
        Assert.Equal("draft-run-spec", envelope.Command);
        Assert.False(envelope.Ok);
        Assert.Null(envelope.RunId);
        Assert.Null(envelope.Data);
        Assert.Equal("knowledge-unavailable", envelope.ErrorCode);
        Assert.Equal("Knowledge unavailable.", envelope.ErrorMessage);
        Assert.Equal("Using cached knowledge", Assert.Single(envelope.Warnings));
    }

    [Theory]
    [InlineData("\"Sol Rign\"", null)]
    [InlineData("[null, 3, false, {}, \"Sol Rign\"]", "Sol Rign")]
    public void Parse_DraftFailureWithMalformedUnresolvedCards_PreservesReadableError(
        string unresolvedCards, string? expectedName)
    {
        var json = $$"""
            {"schemaVersion":1,"tool":"draft-run-spec","ok":false,"knowledgeSource":"local",
             "enabledFlags":[],"data":null,"packet":null,"warnings":[],
             "error":{"code":"unresolved-cards","message":"Unresolved initial deck cards.","unresolvedCards":{{unresolvedCards}} } }
            """;

        var parsed = Parse(json, AgentCliEnvelopeFamily.Tool, "draft-run-spec", exitCode: 4);

        Assert.Equal(AgentCliEnvelopeProblem.None, parsed.Problem);
        var envelope = Assert.IsType<AgentCliEnvelope>(parsed.Envelope);
        Assert.False(envelope.Ok);
        Assert.Equal("unresolved-cards", envelope.ErrorCode);
        Assert.Equal("Unresolved initial deck cards.", envelope.ErrorMessage);
        if (expectedName is null)
        {
            Assert.Empty(envelope.UnresolvedCards);
        }
        else
        {
            Assert.Equal(expectedName, Assert.Single(envelope.UnresolvedCards));
        }
    }

    /// <summary>Verifies that a success envelope cannot override a nonzero exit code.</summary>
    [Fact]
    public void Parse_SuccessEnvelopeOnNonzeroExit_MapsExecutionFailure()
    {
        const int exitCode = 6;
        var parsed = Parse(ValidAgentJson, exitCode: exitCode);

        Assert.Equal(AgentCliEnvelopeProblem.None, parsed.Problem);
        Assert.True(Assert.IsType<AgentCliEnvelope>(parsed.Envelope).Ok);
        Assert.Equal(DeckFlow.Core.Agent.Workbench.AgentWorkbenchOutcome.ExecutionFailure,
            AgentCliOutcomeMapper.Map(parsed, exitCode).Outcome);
    }

    /// <summary>Accepts the run ID newly assigned by init.</summary>
    [Fact]
    public void Parse_InitSuccessWithAssignedRunId_ReturnsAssignedRunId()
    {
        var parsed = ParseInit($$"""{"schemaVersion":1,"command":"init","ok":true,"runId":"{{RunId}}"}""");

        Assert.Equal(AgentCliEnvelopeProblem.None, parsed.Problem);
        var envelope = Assert.IsType<AgentCliEnvelope>(parsed.Envelope);
        Assert.True(envelope.Ok);
        Assert.Equal(Guid.Parse(RunId), envelope.RunId);
    }

    /// <summary>Requires a nonempty GUID for a successful init.</summary>
    [Theory]
    [InlineData("""{"schemaVersion":1,"command":"init","ok":true}""")]
    [InlineData("""{"schemaVersion":1,"command":"init","ok":true,"runId":"00000000-0000-0000-0000-000000000000"}""")]
    public void Parse_InitSuccessWithoutNonemptyRunId_ReportsWrongRunId(string json)
    {
        AssertProblem(AgentCliEnvelopeProblem.WrongRunId, ParseInit(json));
    }

    /// <summary>Preserves the optional run ID on init errors.</summary>
    [Theory]
    [InlineData(RunId)]
    [InlineData(null)]
    public void Parse_InitErrorWithOptionalRunId_ReturnsErrorAndRunId(string? runId)
    {
        var runIdJson = runId is null ? "" : $""","runId":"{runId}" """;
        var parsed = ParseInit($$"""
            {"schemaVersion":1,"command":"init","ok":false,"error":{"code":"MalformedInput"}{{runIdJson}}}
            """);

        Assert.Equal(AgentCliEnvelopeProblem.None, parsed.Problem);
        var envelope = Assert.IsType<AgentCliEnvelope>(parsed.Envelope);
        Assert.False(envelope.Ok);
        Assert.Equal("MalformedInput", envelope.ErrorCode);
        Assert.Equal(runId is null ? (Guid?)null : Guid.Parse(runId), envelope.RunId);
    }

    /// <summary>Rejects init replies without a boolean ok property.</summary>
    [Theory]
    [InlineData("""{"schemaVersion":1,"command":"init"}""")]
    [InlineData("""{"schemaVersion":1,"command":"init","ok":"false"}""")]
    public void Parse_InitReplyWithoutBooleanOk_ReportsNotJson(string json)
    {
        AssertProblem(AgentCliEnvelopeProblem.NotJson, ParseInit(json));
    }

    /// <summary>Rejects a reply for any command other than init.</summary>
    [Fact]
    public void Parse_InitReplyForDifferentCommand_ReportsWrongCommand()
    {
        AssertProblem(AgentCliEnvelopeProblem.WrongCommand,
            ParseInit($$"""{"schemaVersion":1,"command":"status","ok":true,"runId":"{{RunId}}"}"""));
    }

    [Theory]
    [InlineData("status", true)]
    [InlineData("init", false)]
    public void Parse_OutsideAssignedRunIdRule_ReportsWrongRunId(string command, bool expectsAssignedRunId)
    {
        var replyRunId = Guid.NewGuid();
        AssertProblem(AgentCliEnvelopeProblem.WrongRunId,
            Parse($$"""{"schemaVersion":1,"command":"{{command}}","ok":true,"runId":"{{replyRunId}}"}""",
                expectedCommand: command, expectsAssignedRunId: expectsAssignedRunId));
    }

    private static AgentCliEnvelopeParseResult ParseInit(string json)
    {
        var operationId = Guid.NewGuid();
        var invocation = AgentCliCommands.Init(Path.GetFullPath("spec.json"), Path.GetFullPath("budget.json"),
            operationId, AgentCliLimits.Default);
        var result = new AgentCliRunResult(
            operationId, AgentCliCompletion.Exited, 0, Encoding.UTF8.GetBytes(json), false, "",
            TimeSpan.Zero, "deckflow", RunningOperationId: null, StartProblem: null);

        return AgentCliEnvelopeParser.Parse(result, invocation);
    }

    private static AgentCliEnvelopeParseResult Parse(
        string json,
        AgentCliEnvelopeFamily family = AgentCliEnvelopeFamily.Agent,
        string expectedCommand = "status",
        AgentCliCompletion completion = AgentCliCompletion.Exited,
        bool truncated = false,
        int exitCode = 0,
        bool expectsAssignedRunId = false)
    {
        var operationId = Guid.NewGuid();
        var invocation = new AgentCliInvocation(
            [], AgentCliCallKind.ReadOnly, family, expectedCommand,
            family == AgentCliEnvelopeFamily.Agent ? Guid.Parse(RunId) : null,
            operationId, Stdin: null, Timeout: null)
        {
            ExpectsAssignedRunId = expectsAssignedRunId
        };
        var result = new AgentCliRunResult(
            operationId, completion, exitCode, Encoding.UTF8.GetBytes(json), truncated, "",
            TimeSpan.Zero, "deckflow", RunningOperationId: null, StartProblem: null);

        return AgentCliEnvelopeParser.Parse(result, invocation);
    }

    private static void AssertProblem(AgentCliEnvelopeProblem expected, AgentCliEnvelopeParseResult parsed)
    {
        Assert.Equal(expected, parsed.Problem);
        Assert.Null(parsed.Envelope);
    }
}
