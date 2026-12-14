namespace DeckFlow.Core.Agent;

/// <summary>An effect in the closed goldfish model.</summary>
public abstract record AgentGoldfishEffect
{
    private protected AgentGoldfishEffect(AgentGoldfishEffectSource source)
    {
        Source = source;
    }

    /// <summary>Where the effect came from.</summary>
    public AgentGoldfishEffectSource Source { get; }
}
