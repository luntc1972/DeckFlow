using System.Text.Json.Serialization;

namespace DeckFlow.Core.Integration;

/// <summary>Reasons a Spellbook request can have incomplete deck coverage.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SpellbookSubmissionFailure>))]
public enum SpellbookSubmissionFailure
{
    /// <summary>A deck entry belongs to a board Spellbook does not accept.</summary>
    UnrepresentableBoard,

    /// <summary>A deck entry did not reach the request in its zone with its quantity.</summary>
    EntryNotSent,
}
