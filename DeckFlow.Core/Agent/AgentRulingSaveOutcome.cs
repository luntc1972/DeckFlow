namespace DeckFlow.Core.Agent;

/// <summary>Tracks what the saving process recorded about a ruling save.</summary>
public enum AgentRulingSaveOutcome
{
    /// <summary>The attempt was recorded before the external save.</summary>
    Pending,

    /// <summary>The saving process confirmed success.</summary>
    Saved,

    /// <summary>The saving process reported failure.</summary>
    Failed,

    /// <summary>The saving process did not record a result before a later operation recovered the attempt.</summary>
    Unconfirmed
}
