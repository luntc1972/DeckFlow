using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Extensions;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Verifies how Studio records failed CLI calls.</summary>
public sealed class AgentCliFailureRecorderTests : IDisposable
{
    private static readonly AgentCliMappedOutcome Mapped = new(AgentWorkbenchOutcome.ExecutionFailure, AgentErrorCode.StateMissing);
    private readonly FakeAgentHostEnvironment _host = new();
    private readonly AgentCliFailureJournal _journal = new();
    private readonly CapturingLoggerProvider _provider = new();
    private readonly ILoggerFactory _loggerFactory;
    private readonly AgentCliFailureRecorder _recorder;

    /// <summary>Creates a recorder with an isolated journal and warning capture.</summary>
    public AgentCliFailureRecorderTests()
    {
        _loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(_provider));
        _recorder = new(_host, new AgentCliFailureLog(_loggerFactory.CreateLogger<AgentCliFailureLog>()), _journal);
    }

    /// <summary>Verifies the failure and its single warning share the invocation's operation ID.</summary>
    [Fact]
    public void Record_FailedCall_JournalsAndLogsTheReturnedFailure()
    {
        var (invocation, run, parse) = FailedCall();

        var failure = _recorder.Record(invocation, run, parse, Mapped);

        Assert.Same(failure, _journal.Find(invocation.OperationId));
        AssertWarning(invocation.OperationId, "state missing");
    }

    /// <summary>Verifies the replacement affects the sentence while preserving the failure diagnostics.</summary>
    [Fact]
    public void Record_ReplacementSentence_ChangesOnlyTheSentence()
    {
        var (invocation, run, parse) = FailedCall();
        var original = _recorder.Record(invocation, run, parse, Mapped);

        const string replacement = "Studio could not load the run.";
        var failure = _recorder.Record(invocation, run, parse, Mapped, () => replacement);

        var recorded = Assert.IsType<AgentCliFailure>(_journal.Find(invocation.OperationId));
        Assert.Same(failure, recorded);
        Assert.Equal(replacement, recorded.Sentence);
        Assert.Equal(original.CliErrorCode, recorded.CliErrorCode);
        Assert.Equal(original.CorrelationId, recorded.CorrelationId);
        Assert.Equal<AgentCliFailureDetail>(original.Details, recorded.Details);
        Assert.Equal<string>(original.UnresolvedCards, recorded.UnresolvedCards);
    }

    /// <summary>Verifies the default sentence with an absent or empty replacement source.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Record_NoReplacementSentence_KeepsTheSentenceOfTheFailure(bool hasSentenceSource)
    {
        var (invocation, run, parse) = FailedCall();
        Func<string?>? getSentence = hasSentenceSource ? () => null : null;

        var failure = _recorder.Record(invocation, run, parse, Mapped, getSentence);

        Assert.Equal("The saved agent run state is missing.", failure.Sentence);
        Assert.Same(failure, _journal.Find(invocation.OperationId));
    }

    /// <summary>Verifies that a path under the configured run root is scrubbed in both records.</summary>
    [Fact]
    public void Record_PathUnderRunRoot_IsHiddenInJournalAndLog()
    {
        var root = Path.Combine(Path.GetTempPath(), "deckflow-recorder-runs");
        _host.Variables[IAgentHostEnvironment.RunRootVariable] = root;
        var diagnostic = $"Could not read {Path.Combine(root, "state.json")}";
        var (invocation, run, parse) = FailedCall(diagnostic, diagnostic);

        _recorder.Record(invocation, run, parse, Mapped);

        var recorded = Assert.IsType<AgentCliFailure>(_journal.Find(invocation.OperationId));
        Assert.Equal("Could not read <run root>", Assert.Single(recorded.Details, detail => detail.Label == "Message").Value);
        AssertWarning(invocation.OperationId, "Could not read <run root>");
    }

    /// <summary>Verifies the single recorder registration uses the journal's scoped lifetime.</summary>
    [Fact]
    public void AddAgentWorkbench_FailureRecorder_IsRegisteredScoped()
    {
        var services = new ServiceCollection();
        services.AddAgentWorkbench();

        var registration = Assert.Single(services, service => service.ServiceType == typeof(AgentCliFailureRecorder));
        Assert.Equal(ServiceLifetime.Scoped, registration.Lifetime);
    }

    /// <inheritdoc />
    public void Dispose() => _loggerFactory.Dispose();

    private void AssertWarning(Guid operationId, string stderr)
    {
        var entry = Assert.Single(_provider.Logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal($"Agent CLI call {operationId} status failed: completion Exited, exit 6, code StateMissing, arguments status, stderr {stderr}",
            entry.Message);
    }

    private static (AgentCliInvocation Invocation, AgentCliRunResult Run, AgentCliEnvelopeParseResult Parse) FailedCall(
        string message = "Run state was missing", string stderr = "state missing")
    {
        var invocation = new AgentCliInvocation(["status"], AgentCliCallKind.ReadOnly, AgentCliEnvelopeFamily.Agent,
            "status", null, Guid.NewGuid(), null, null);
        var stdout = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            command = "status",
            ok = false,
            error = new { code = "StateMissing", message }
        });
        var run = new AgentCliRunResult(invocation.OperationId, AgentCliCompletion.Exited, 6, stdout, false, stderr,
            TimeSpan.Zero, "deckflow", null, null);
        return (invocation, run, AgentCliEnvelopeParser.Parse(run, invocation));
    }
}
