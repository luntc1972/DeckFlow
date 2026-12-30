using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>An effect in the closed goldfish model.</summary>
[JsonDerivedType(typeof(AgentGoldfishDraw), "draw")]
[JsonDerivedType(typeof(AgentGoldfishManaProducer), "manaProducer")]
[JsonDerivedType(typeof(AgentGoldfishRitual), "ritual")]
[JsonDerivedType(typeof(AgentGoldfishTutor), "tutor")]
public abstract record AgentGoldfishEffect
{
    /// <summary>Describes an effect recognized by the agent’s goldfish rules parser.</summary>
    private protected AgentGoldfishEffect(AgentGoldfishEffectSource source)
    {
        Source = source;
    }

    /// <summary>Where the effect came from.</summary>
    public AgentGoldfishEffectSource Source { get; }
}
