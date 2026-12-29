using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Extensions;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Validates the default Workbench service registrations.</summary>
public sealed class AgentWorkbenchCompositionTests
{
    /// <summary>Validates the Workbench registrations and the shared runner lifetime.</summary>
    [Fact]
    public void AddAgentWorkbench_ValidatedProvider_ResolvesScopedServicesAndSharesRunner()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddAgentWorkbench();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });
        using var firstScope = provider.CreateScope();
        using var secondScope = provider.CreateScope();

        Assert.NotNull(firstScope.ServiceProvider.GetRequiredService<AgentWorkbenchCoordinator>());
        Assert.IsType<AgentSetupCheck>(firstScope.ServiceProvider.GetRequiredService<IAgentSetupCheck>());
        Assert.IsType<AgentRunService>(firstScope.ServiceProvider.GetRequiredService<IAgentRunService>());
        Assert.Same(firstScope.ServiceProvider.GetRequiredService<IAgentCliRunner>(),
            secondScope.ServiceProvider.GetRequiredService<IAgentCliRunner>());
    }

    /// <summary>Resolves the CLI proposal adapter and its guard within each scope.</summary>
    [Fact]
    public void AddAgentWorkbench_ProposalService_IsTheCliAdapter()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddAgentWorkbench();

        Assert.Equal(ServiceLifetime.Scoped,
            Assert.Single(services, service => service.ServiceType == typeof(IAgentProposalService)).Lifetime);
        Assert.Equal(ServiceLifetime.Scoped,
            Assert.Single(services, service => service.ServiceType == typeof(AgentProposalDecisionGuard)).Lifetime);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        Assert.IsType<AgentProposalService>(scope.ServiceProvider.GetRequiredService<IAgentProposalService>());
    }

    /// <summary>Keeps read state, the cache, coordination, and failure history within their scope.</summary>
    [Fact]
    public void AddAgentWorkbench_ReadServices_UsesScopedLifetimes()
    {
        var services = new ServiceCollection();
        services.AddAgentWorkbench();

        foreach (var serviceType in new[]
        {
            typeof(AgentRunReadCache), typeof(AgentWorkbenchReadStatus),
            typeof(AgentWorkbenchCoordinator), typeof(AgentCliFailureJournal)
        })
        {
            Assert.Equal(ServiceLifetime.Scoped, Assert.Single(services, service => service.ServiceType == serviceType).Lifetime);
        }
    }
}
