namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Records feedback for future review (design section 7). There is no CLI feedback verb.</summary>
/// <remarks>Feedback is never authorization or measured evidence.</remarks>
public interface IAgentFeedbackService
{
    /// <summary>Records the feedback entry.</summary>
    Task<AgentWorkbenchResult> RecordFeedbackAsync(AgentFeedbackEntry entry, CancellationToken cancellationToken = default);
}
