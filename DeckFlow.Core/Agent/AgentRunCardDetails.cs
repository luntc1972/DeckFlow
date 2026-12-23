namespace DeckFlow.Core.Agent;

/// <summary>Marks the initial catalog of a run that stores card details.</summary>
public sealed record AgentRunCardDetails
{
    /// <summary>Gets whether category lookup data was available for the run.</summary>
    public bool CategoryDataAvailable { get; init; }
}
