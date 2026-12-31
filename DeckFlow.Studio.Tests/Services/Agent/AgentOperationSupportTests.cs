using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Extensions;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Verifies adapter support and its effect on proposal operation availability.</summary>
public sealed class AgentOperationSupportTests
{
    private static readonly AgentWorkbenchOperation[] ProposalOperations =
    [
        AgentWorkbenchOperation.Preview, AgentWorkbenchOperation.Apply, AgentWorkbenchOperation.Reject,
        AgentWorkbenchOperation.Rollback, AgentWorkbenchOperation.Import, AgentWorkbenchOperation.CompareAnalyze,
        AgentWorkbenchOperation.CompareRevisions, AgentWorkbenchOperation.Finish
    ];

    /// <summary>Allows both decisions with the CLI adapter.</summary>
    [Fact]
    public void RealAdapter_ApplyAndReject_AreAvailable()
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();

        Assert.Null(GetReason(scope.ServiceProvider, AgentWorkbenchOperation.Apply));
        Assert.Null(GetReason(scope.ServiceProvider, AgentWorkbenchOperation.Reject));
    }

    /// <summary>Keeps the agent-session reason for each unsupported proposal operation.</summary>
    [Theory]
    [InlineData(AgentWorkbenchOperation.Preview)]
    [InlineData(AgentWorkbenchOperation.Rollback)]
    [InlineData(AgentWorkbenchOperation.Import)]
    [InlineData(AgentWorkbenchOperation.CompareAnalyze)]
    [InlineData(AgentWorkbenchOperation.CompareRevisions)]
    [InlineData(AgentWorkbenchOperation.Finish)]
    public void RealAdapter_OtherOperation_KeepsAgentSessionReason(AgentWorkbenchOperation operation)
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();

        Assert.Equal(AgentWorkbenchMessages.AgentSessionOnly, GetReason(scope.ServiceProvider, operation));
    }

    /// <summary>Requires an explicit support expectation for every Workbench operation.</summary>
    [Fact]
    public void RealAdapter_EveryOperationOfTheEnum_IsDecidedExplicitly()
    {
        var expected = new Dictionary<AgentWorkbenchOperation, bool>
        {
            [AgentWorkbenchOperation.DraftRunSpec] = false,
            [AgentWorkbenchOperation.Initialize] = false,
            [AgentWorkbenchOperation.Status] = false,
            [AgentWorkbenchOperation.Observe] = false,
            [AgentWorkbenchOperation.Discover] = false,
            [AgentWorkbenchOperation.Preview] = false,
            [AgentWorkbenchOperation.Apply] = true,
            [AgentWorkbenchOperation.Reject] = true,
            [AgentWorkbenchOperation.Rollback] = false,
            [AgentWorkbenchOperation.Import] = false,
            [AgentWorkbenchOperation.CompareAnalyze] = false,
            [AgentWorkbenchOperation.CompareRevisions] = false,
            [AgentWorkbenchOperation.Finish] = false,
            [AgentWorkbenchOperation.Ruling] = false
        };
        Assert.Equal(Enum.GetValues<AgentWorkbenchOperation>(), expected.Keys.OrderBy(operation => operation).ToArray());

        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        IAgentOperationSupport support = Assert.IsType<AgentProposalService>(
            scope.ServiceProvider.GetRequiredService<IAgentProposalService>());

        foreach (var (operation, isSupported) in expected)
        {
            Assert.Equal(isSupported, support.Supports(operation));
        }
    }

    /// <summary>Keeps the agent-session reason for every disconnected proposal operation.</summary>
    [Fact]
    public void NotConnected_AllProposalOperations_KeepReason()
    {
        using var provider = CreateProvider(new NotConnectedAgentProposalService());
        using var scope = provider.CreateScope();

        foreach (var operation in ProposalOperations)
        {
            Assert.Equal(AgentWorkbenchMessages.AgentSessionOnly, GetReason(scope.ServiceProvider, operation));
        }
    }

    /// <summary>Treats a proposal service without a support declaration as complete.</summary>
    [Fact]
    public void ServiceWithoutSupportInterface_IsFullySupported()
    {
        using var provider = CreateProvider(new FakeAgentServices(AgentMode.Tune));
        using var scope = provider.CreateScope();

        foreach (var operation in ProposalOperations)
        {
            Assert.Null(GetReason(scope.ServiceProvider, operation));
        }
    }

    private static ServiceProvider CreateProvider(IAgentProposalService? proposals = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddAgentWorkbench();
        if (proposals is not null)
        {
            services.AddSingleton(proposals);
        }

        return services.BuildServiceProvider();
    }

    private static string? GetReason(IServiceProvider provider, AgentWorkbenchOperation operation)
    {
        var sample = Assert.IsType<AgentWorkbenchSnapshot>(PreviewAgentWorkbenchData.Find("sample-tune"));
        return provider.GetRequiredService<AgentWorkbenchCoordinator>()
            .GetOperationUnavailableReason(sample with { IsPreview = false }, operation, null);
    }
}
