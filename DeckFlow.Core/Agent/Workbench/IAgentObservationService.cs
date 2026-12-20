namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Provides observations and discovery for a Workbench run (design C).</summary>
/// <remarks>
/// Validate the case-sensitive role against scorable Cut Lab role keys at the adapter boundary.
/// In Tune and Trim the primary revision must be current. The comparison revision may be any stored revision.
/// </remarks>
public interface IAgentObservationService
{
    /// <summary>Observes a revision using <c>agent observe</c> (design C).</summary>
    Task<AgentWorkbenchResult<AgentObservationResult>> ObserveAsync(AgentObserveRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default);

    /// <summary>Discovers candidates by role using <c>agent discover</c> (design C).</summary>
    Task<AgentWorkbenchResult<AgentObservationResult>> DiscoverAsync(AgentDiscoverRequest request,
        AgentWorkbenchOperationContext context, CancellationToken cancellationToken = default);
}
