using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>Completeness of the provider row scan.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AgentSpellbookScan>))]
public enum AgentSpellbookScan
{
    /// <summary>All relevant rows were scanned.</summary>
    Complete,

    /// <summary>Some relevant rows could not be scanned.</summary>
    Incomplete,
}
