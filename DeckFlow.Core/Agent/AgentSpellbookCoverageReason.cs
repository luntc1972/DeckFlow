using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>Reason the submitted board does not match.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AgentSpellbookCoverageReason>))]
public enum AgentSpellbookCoverageReason
{
    /// <summary>The board could not be represented.</summary>
    UnrepresentableBoard,

    /// <summary>A board entry was not submitted.</summary>
    EntryNotSent,
}
