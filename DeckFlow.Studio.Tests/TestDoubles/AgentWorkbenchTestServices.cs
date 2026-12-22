using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Extensions;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DeckFlow.Studio.Tests;

/// <summary>Configures Workbench tests for sample data or an isolated run store.</summary>
internal static class AgentWorkbenchTestServices
{
    /// <summary>Registers the Workbench with the sample-data run service.</summary>
    public static IServiceCollection AddPreviewAgentWorkbench(this IServiceCollection services) =>
        services.AddAgentWorkbench()
            .AddScoped<IAgentRunService, NotConnectedAgentRunService>()
            .AddSingleton<IAgentSetupCheck>(new FakeAgentSetupCheck(FakeAgentSetupCheck.Ready(@"C:\fake-runs")));

    /// <summary>Registers the Workbench with the real run service and a test-provided run root.</summary>
    /// <param name="services">The test service collection.</param>
    /// <param name="runRoot">The isolated run store root.</param>
    /// <param name="cliPath">The optional CLI path setting.</param>
    /// <returns>The service collection for chaining registrations.</returns>
    public static IServiceCollection AddStoreBackedAgentWorkbench(
        this IServiceCollection services, string runRoot, string? cliPath = null)
    {
        services.TryAddSingleton<IConfiguration>(_ =>
        {
            var builder = new ConfigurationBuilder();
            if (cliPath is not null)
            {
                builder.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [$"{AgentWorkbenchOptions.SectionName}:{nameof(AgentWorkbenchOptions.CliPath)}"] = cliPath
                });
            }

            return builder.Build();
        });

        return services.AddAgentWorkbench()
            .AddSingleton<IAgentHostEnvironment>(new FakeAgentHostEnvironment
            {
                Variables = { [IAgentHostEnvironment.RunRootVariable] = runRoot }
            })
            .AddSingleton<IAgentRunRootProbe, LocalRunRootProbe>()
            .AddSingleton<IAgentSetupCheck>(new FakeAgentSetupCheck(FakeAgentSetupCheck.Ready(runRoot)));
    }

    private sealed class LocalRunRootProbe : IAgentRunRootProbe
    {
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }
}
