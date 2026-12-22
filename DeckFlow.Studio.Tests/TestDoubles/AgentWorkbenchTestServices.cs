using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Extensions;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Tests;

/// <summary>Configures Workbench tests for sample data or an isolated run store.</summary>
internal static class AgentWorkbenchTestServices
{
    /// <summary>Registers the Workbench with the sample-data run service.</summary>
    public static IServiceCollection AddPreviewAgentWorkbench(this IServiceCollection services) =>
        services.AddAgentWorkbench().AddScoped<IAgentRunService, NotConnectedAgentRunService>();

    /// <summary>Registers the Workbench with the real run service and a test-provided run root.</summary>
    public static IServiceCollection AddStoreBackedAgentWorkbench(this IServiceCollection services, string runRoot) =>
        services.AddAgentWorkbench()
            .AddSingleton<IAgentHostEnvironment>(new FakeAgentHostEnvironment
            {
                Variables = { [IAgentHostEnvironment.RunRootVariable] = runRoot }
            })
            .AddSingleton<IAgentRunRootProbe, LocalRunRootProbe>();

    private sealed class LocalRunRootProbe : IAgentRunRootProbe
    {
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }
}
