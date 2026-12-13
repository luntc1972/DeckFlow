namespace DeckFlow.Core.Agent;

/// <summary>Summarizes the selected deck and the run's applied decisions and evidence.</summary>
public sealed record AgentRunOutcome
{
    /// <summary>Gets the final revision, or the current revision when the run is open.</summary>
    public required Guid SelectedRevisionId { get; init; }

    /// <summary>Gets whether a finish decision selected the deck.</summary>
    public bool IsFinalized { get; init; }

    /// <summary>Gets the selected deck by canonical card ID, zone and quantity.</summary>
    public IReadOnlyList<AgentCardQuantity> Decklist { get; init; } = [];

    /// <summary>Gets every applied revision in decision order, including revisions later rolled back.</summary>
    public IReadOnlyList<AgentAppliedRevisionOutcome> AppliedRevisions { get; init; } = [];

    /// <summary>Gets required packages verified in the selected deck.</summary>
    public IReadOnlyList<string> PreservedRequiredPackageIds { get; init; } = [];

    /// <summary>Gets required packages whose card quantities are missing from the selected deck.</summary>
    public IReadOnlyList<string> LostRequiredPackageIds { get; init; } = [];

    /// <summary>Gets required packages present by card quantity whose conditions or paths could not be verified.</summary>
    public IReadOnlyList<string> UnverifiedRequiredPackageIds { get; init; } = [];

    /// <summary>Gets the stopping reason when one has been established.</summary>
    public AgentEvaluationStoppingReason? StoppingReason { get; init; }

    /// <summary>Gets unresolved goals, gates and evidence limitations.</summary>
    public IReadOnlyList<string> Uncertainties { get; init; } = [];
}
