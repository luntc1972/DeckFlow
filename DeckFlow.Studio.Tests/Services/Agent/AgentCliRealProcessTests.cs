using System.Text.Json;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Services.Agent;
using DeckFlow.Studio.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Verifies that Studio can start the checkout CLI with its production child environment.</summary>
public sealed class AgentCliRealProcessTests
{
    /// <summary>Runs agent status against an empty run root on Windows.</summary>
    [RealCliFact]
    public async Task RunAsync_RealCliStatusForUnknownRun_ReturnsStateMissingEnvelope()
    {
        var cliPath = AgentRealCli.FindCli();
        Assert.True(File.Exists(cliPath), $"The CLI apphost is missing at {cliPath}. Build the CLI for the test configuration and framework.");

        var runRoot = Directory.CreateTempSubdirectory("DeckFlowStudioCli-");
        try
        {
            await using var provider = AgentRealCli.BuildProvider(cliPath, runRoot.FullName);
            var runner = provider.GetRequiredService<IAgentCliRunner>();
            var invocation = AgentCliCommands.Status(Guid.NewGuid(), Guid.NewGuid(), AgentCliLimits.Default);
            using var timeout = new CancellationTokenSource(AgentRealCli.ProcessTimeout);
            var result = await runner.RunAsync(invocation, timeout.Token).WaitAsync(AgentRealCli.ProcessTimeout);

            Assert.True(result.ExitCode == 4,
                $"Expected CLI exit code 4, got {result.ExitCode} ({result.Completion}). {result.StartProblem} {result.StderrTail}");
            using var envelope = JsonDocument.Parse(result.Stdout);
            Assert.Equal(1, envelope.RootElement.GetProperty("schemaVersion").GetInt32());
            Assert.Equal("StateMissing", envelope.RootElement.GetProperty("error").GetProperty("code").GetString());
        }
        finally
        {
            runRoot.Delete(recursive: true);
        }
    }

    /// <summary>Checks that malformed init input produces an error before a run is created.</summary>
    [RealCliFact]
    public async Task RunAsync_RealCliInitWithMalformedSpec_ReturnsErrorWithoutCreatingRun()
    {
        var cliPath = AgentRealCli.FindCli();
        Assert.True(File.Exists(cliPath), $"The CLI apphost is missing at {cliPath}. Build the CLI for the test configuration and framework.");

        var runRoot = Directory.CreateTempSubdirectory("DeckFlowStudioCli-");
        try
        {
            var specPath = Path.Combine(runRoot.FullName, "run spec.json");
            var budgetPath = Path.Combine(runRoot.FullName, "run budget.json");
            File.WriteAllText(specPath, "{");
            File.WriteAllText(budgetPath, "{}");
            await using var starter = new CountingAgentCliProcessStarter();
            await using var provider = AgentRealCli.BuildProvider(cliPath, runRoot.FullName, starter);
            var runner = provider.GetRequiredService<IAgentCliRunner>();
            var invocation = AgentCliCommands.Init(specPath, budgetPath, Guid.NewGuid(), AgentCliLimits.Default);
            using var timeout = new CancellationTokenSource(AgentRealCli.ProcessTimeout);
            var result = await runner.RunAsync(invocation, timeout.Token).WaitAsync(AgentRealCli.ProcessTimeout);
            var parsed = AgentCliEnvelopeParser.Parse(result, invocation);

            Assert.True(result.ExitCode == 2,
                $"Expected CLI exit code 2, got {result.ExitCode} ({result.Completion}). {result.StartProblem} {result.StderrTail}");
            Assert.Equal(AgentCliEnvelopeProblem.None, parsed.Problem);
            var envelope = Assert.IsType<AgentCliEnvelope>(parsed.Envelope);
            Assert.False(envelope.Ok);
            Assert.Equal("MalformedInput", envelope.ErrorCode);
            Assert.Null(envelope.RunId);
            Assert.False(Directory.Exists(Path.Combine(runRoot.FullName, "agent-runs")));
        }
        finally
        {
            runRoot.Delete(recursive: true);
        }
    }

    /// <summary>Checks the real CLI's early input error without loading a deck.</summary>
    [RealCliFact]
    public async Task Draft_ExistingOutputFile_ReturnsInputError()
    {
        var cliPath = AgentRealCli.FindCli();
        Assert.True(File.Exists(cliPath), $"The CLI apphost is missing at {cliPath}. Build the CLI for the test configuration and framework.");

        var runRoot = Directory.CreateTempSubdirectory("DeckFlowStudioCli-");
        try
        {
            var output = Path.Combine(runRoot.FullName, "draft.json");
            File.WriteAllText(output, "existing");
            await using var provider = AgentRealCli.BuildProvider(cliPath, runRoot.FullName);
            var runner = provider.GetRequiredService<IAgentCliRunner>();
            var invocation = AgentCliCommands.DraftRunSpec(new AgentDraftRunSpecRequest
            {
                SourceKind = AgentDraftDeckSourceKind.DecklistText,
                Source = "1 Sol Ring"
            }, output, Guid.NewGuid(), AgentCliLimits.Default);

            using var timeout = new CancellationTokenSource(AgentRealCli.ProcessTimeout);
            var result = await runner.RunAsync(invocation, timeout.Token).WaitAsync(AgentRealCli.ProcessTimeout);
            var parsed = AgentCliEnvelopeParser.Parse(result, invocation);
            var mapped = AgentCliOutcomeMapper.Map(parsed, result.ExitCode);

            Assert.Equal(AgentCliEnvelopeProblem.None, parsed.Problem);
            var envelope = Assert.IsType<AgentCliEnvelope>(parsed.Envelope);
            Assert.Equal("input", envelope.ErrorCode);
            Assert.Contains("Output file already exists", envelope.ErrorMessage);
            Assert.Equal(AgentWorkbenchOutcome.MalformedInput, mapped.Outcome);
            Assert.Equal("existing", File.ReadAllText(output));
        }
        finally
        {
            runRoot.Delete(recursive: true);
        }
    }

    /// <summary>Checks that the draft command accepts only an absolute output path.</summary>
    [Fact]
    public void DraftRunSpec_RelativeOutputPath_ThrowsArgumentException()
    {
        var request = new AgentDraftRunSpecRequest
        {
            SourceKind = AgentDraftDeckSourceKind.Url,
            Source = "https://example.com/decks/123"
        };

        Assert.Throws<ArgumentException>("outputPath",
            () => AgentCliCommands.DraftRunSpec(request, "run-spec.json", Guid.NewGuid(), AgentCliLimits.Default));
    }
}
