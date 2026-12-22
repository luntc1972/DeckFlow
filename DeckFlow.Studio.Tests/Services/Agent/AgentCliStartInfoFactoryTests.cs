using System.Text;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Tests typed status calls and direct CLI process configuration.</summary>
public sealed class AgentCliStartInfoFactoryTests
{
    /// <summary>Verifies status arguments, metadata, and identifier validation.</summary>
    [Fact]
    public void Status_ValidAndEmptyIds_BuildsReadOnlyCallOrThrows()
    {
        var runId = Guid.Parse("22a6dbb6-d3cd-4b96-aa7c-617b2f19805c");
        var operationId = Guid.NewGuid();
        var limits = AgentCliLimits.Default with { ReadOnlyTimeout = TimeSpan.FromSeconds(12) };

        var invocation = AgentCliCommands.Status(runId, operationId, limits);

        Assert.Equal(new[] { "agent", "status", "22a6dbb6-d3cd-4b96-aa7c-617b2f19805c" }, invocation.Arguments.ToArray());
        Assert.Equal(AgentCliCallKind.ReadOnly, invocation.Kind);
        Assert.Equal(AgentCliEnvelopeFamily.Agent, invocation.Family);
        Assert.Equal("status", invocation.ExpectedCommand);
        Assert.Equal<Guid?>(runId, invocation.RunId);
        Assert.Equal(operationId, invocation.OperationId);
        Assert.Null(invocation.Stdin);
        Assert.Equal<TimeSpan?>(limits.ReadOnlyTimeout, invocation.Timeout);
        Assert.Throws<ArgumentException>("runId", () => AgentCliCommands.Status(Guid.Empty, operationId, limits));
        Assert.Throws<ArgumentException>("operationId", () => AgentCliCommands.Status(runId, Guid.Empty, limits));
    }

    /// <summary>Verifies redirection, direct execution, and exact environment isolation.</summary>
    [Fact]
    public void Create_AllowListedEnvironment_ConfiguresDirectExecution()
    {
        var cli = CreateLocation();
        var invocation = AgentCliCommands.Status(Guid.NewGuid(), Guid.NewGuid(), AgentCliLimits.Default);
        var environment = new Dictionary<string, string>
        {
            [IAgentHostEnvironment.RunRootVariable] = Path.GetTempPath(),
            ["SystemRoot"] = "test-system-root"
        };

        var startInfo = AgentCliStartInfoFactory.Create(cli, invocation, environment);

        Assert.Equal(cli.Path, startInfo.FileName);
        Assert.Equal(invocation.Arguments.ToArray(), startInfo.ArgumentList.ToArray());
        Assert.Empty(startInfo.Arguments);
        Assert.False(startInfo.UseShellExecute);
        Assert.True(startInfo.CreateNoWindow);
        Assert.True(startInfo.RedirectStandardInput);
        Assert.True(startInfo.RedirectStandardOutput);
        Assert.True(startInfo.RedirectStandardError);
        Assert.Equal(Path.GetDirectoryName(cli.Path), startInfo.WorkingDirectory);
        var encoding = Assert.IsType<UTF8Encoding>(startInfo.StandardInputEncoding);
        Assert.Equal(Encoding.UTF8.CodePage, encoding.CodePage);
        Assert.Empty(encoding.GetPreamble());
        Assert.Equal(environment.Keys.Order(StringComparer.Ordinal).ToArray(),
            startInfo.Environment.Keys.Order(StringComparer.Ordinal).ToArray());
        foreach (var pair in environment)
        {
            Assert.Equal(pair.Value, startInfo.Environment[pair.Key]);
        }
    }

    /// <summary>Verifies that special characters do not change argument boundaries.</summary>
    [Fact]
    public void Create_SpecialCharacterArguments_KeepsEachVerbatim()
    {
        string[] arguments = ["contains spaces", "contains \"quotes\"", "-leading-dash", ""];
        var invocation = AgentCliCommands.Status(Guid.NewGuid(), Guid.NewGuid(), AgentCliLimits.Default);
        invocation = invocation with { Arguments = arguments };

        var startInfo = AgentCliStartInfoFactory.Create(
            CreateLocation(), invocation, new Dictionary<string, string>());

        Assert.Equal(arguments, startInfo.ArgumentList.ToArray());
    }

    private static AgentCliLocation CreateLocation() => new()
    {
        Path = Path.Combine(Path.GetTempPath(), "DeckFlow.CLI.exe"),
        Source = AgentCliPathSource.Override,
        IsUsable = true
    };
}
