using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>Coverage of the requested board.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AgentSpellbookCoverage>))]
public enum AgentSpellbookCoverage
{
    /// <summary>The submitted board matches the deck revision.</summary>
    Exact,

    /// <summary>The submitted board does not match the deck revision.</summary>
    Unsupported,
}
