using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Extensions;

/// <summary>Registers the Studio Agent Workbench services.</summary>
public static class AgentWorkbenchServiceCollectionExtensions
{
    /// <summary>Adds the scoped Workbench coordinator and disconnected adapters.</summary>
    /// <param name="services">The Studio service collection.</param>
    /// <returns>The service collection for chaining registrations.</returns>
    public static IServiceCollection AddAgentWorkbench(this IServiceCollection services)
    {
        // Why: Replace these registrations with the real adapters described in design 6.1/6.2 and ADR 0012.
        services.AddScoped<IAgentRunService, NotConnectedAgentRunService>();
        services.AddScoped<IAgentObservationService, NotConnectedAgentObservationService>();
        services.AddScoped<IAgentProposalService, NotConnectedAgentProposalService>();
        services.AddScoped<IAgentConversationService, NotConnectedAgentConversationService>();
        services.AddScoped<IAgentFeedbackService, NotConnectedAgentFeedbackService>();
        services.AddScoped<IAgentExecutionPolicy, NotConnectedAgentExecutionPolicy>();
        services.AddScoped<AgentWorkbenchCoordinator>();
        services.AddScoped<AgentWorkbenchSessionState>();
        return services;
    }
}
