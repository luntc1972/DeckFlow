namespace DeckFlow.Studio.Models.Agent;

/// <summary>The latest recorded decision associated with a proposal.</summary>
/// <param name="Outcome">The outcome established by the record.</param>
/// <param name="DecidedAt">When the decision was recorded.</param>
/// <param name="Reason">The recorded rationale, when available.</param>
/// <param name="CardsIn">The cards the proposal adds.</param>
/// <param name="CardsOut">The cards the proposal removes.</param>
/// <param name="NewRevisionLabel">The resulting revision label for an accepted proposal.</param>
public sealed record AgentLastDecision(
    AgentProposalDecisionOutcome Outcome,
    DateTimeOffset DecidedAt,
    string? Reason,
    IReadOnlyList<AgentCardChange> CardsIn,
    IReadOnlyList<AgentCardChange> CardsOut,
    string? NewRevisionLabel);
