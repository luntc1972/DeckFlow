using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DeckFlow.Studio.Extensions;

/// <summary>Registers the Studio Agent Workbench services.</summary>
public static class AgentWorkbenchServiceCollectionExtensions
{
    /// <summary>Adds the scoped Workbench coordinator, store-backed run service, and remaining disconnected adapters.</summary>
    /// <param name="services">The Studio service collection.</param>
    /// <returns>The service collection for chaining registrations.</returns>
    public static IServiceCollection AddAgentWorkbench(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IAgentHostEnvironment, SystemAgentHostEnvironment>();
        services.TryAddSingleton<IAgentRunRootProbe, DriveInfoAgentRunRootProbe>();
        services.AddLogging();
        services.AddOptions<AgentWorkbenchOptions>().BindConfiguration(AgentWorkbenchOptions.SectionName);
        services.AddSingleton<AgentCliLocator>();
        services.AddScoped<IAgentSetupCheck, AgentSetupCheck>();
        services.AddSingleton<AgentCliInFlightRegistry>();
        services.AddSingleton<IAgentCliProcessStarter, SystemAgentCliProcessStarter>();
        services.AddSingleton(AgentCliLimits.Default);
        services.AddSingleton<IAgentCliRunner, AgentCliRunner>();
        services.AddSingleton<AgentCliFailureLog>();
        services.AddScoped<AgentCliFailureJournal>();
        services.AddScoped<AgentRunReadCache>();
        services.AddScoped<AgentWorkbenchReadStatus>();
        services.AddSingleton(static provider => new AgentRunStoreReader(
            provider.GetRequiredService<IAgentHostEnvironment>().GetEnvironmentVariable(IAgentHostEnvironment.RunRootVariable),
            provider.GetRequiredService<IAgentRunRootProbe>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddScoped<IAgentRunService, AgentRunService>();

        // Why: The remaining adapters are not connected yet. See design 6.1/6.2 and ADR 0012.
        services.AddScoped<IAgentObservationService, NotConnectedAgentObservationService>();
        services.AddScoped<IAgentProposalService, NotConnectedAgentProposalService>();
        services.AddScoped<IAgentConversationService, NotConnectedAgentConversationService>();
        services.AddScoped<IAgentFeedbackService, NotConnectedAgentFeedbackService>();
        services.AddScoped<IAgentExecutionPolicy, NotConnectedAgentExecutionPolicy>();
        services.AddScoped<AgentWorkbenchCoordinator>();
        services.AddScoped<AgentWorkbenchSessionState>();
        services.AddScoped<AgentRunSetupCoordinator>();
        // Match Program.ResolveStudioDataDirectory, which owns the Studio startup path.
        var dataDir = Environment.GetEnvironmentVariable(IAgentHostEnvironment.RunRootVariable);
        var studioDirectory = Path.GetFullPath(string.IsNullOrWhiteSpace(dataDir)
            ? Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "studio")
            : Path.Combine(dataDir, "studio"));
        services.TryAddSingleton(provider => new AgentRunDraftStorage(
            studioDirectory, provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<AgentRunDraftStorage>>()));
        return services;
    }
}
