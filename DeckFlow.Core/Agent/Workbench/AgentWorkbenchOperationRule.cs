namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Represents the CLI mapping and availability rules for one operation.</summary>
public sealed record AgentWorkbenchOperationRule
{
    /// <summary>Gets the operation.</summary>
    public required AgentWorkbenchOperation Operation { get; init; }

    /// <summary>Gets the CLI verb or fixed command form.</summary>
    public required string CliVerb { get; init; }

    /// <summary>Gets whether the operation requires the owner caller.</summary>
    public bool OwnerOnly { get; init; }

    /// <summary>Gets the allowed run modes. An empty list describes a pre-run operation.</summary>
    public required IReadOnlyList<AgentMode> AllowedModes { get; init; }

    /// <summary>Gets the primary charge before conditional rules are applied.</summary>
    public AgentWorkbenchChargedCounter ChargedCounter { get; init; }

    /// <summary>Gets the additional counter charged if goal measurement is reserved.</summary>
    public AgentWorkbenchChargedCounter? ConditionalSecondCharge { get; init; }

    /// <summary>Gets the default exhaustion gate.</summary>
    public AgentWorkbenchExhaustionGate ExhaustionGate { get; init; }

    /// <summary>Gets any conditional rules.</summary>
    public string? Notes { get; init; }
}
