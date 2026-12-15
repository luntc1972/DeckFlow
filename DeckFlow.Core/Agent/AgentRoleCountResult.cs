namespace DeckFlow.Core.Agent;

/// <summary>The result of counting a role, or the reason the count was omitted.</summary>
public sealed record AgentRoleCountResult
{
    internal AgentRoleCountResult(decimal value) => Value = value;

    internal AgentRoleCountResult(string omissionReason) => OmissionReason = omissionReason;

    /// <summary>The total quantity of cards assigned the role, when measurable.</summary>
    public decimal? Value { get; private init; }

    /// <summary>The reason a complete count could not be measured, when omitted.</summary>
    public string? OmissionReason { get; private init; }
}
