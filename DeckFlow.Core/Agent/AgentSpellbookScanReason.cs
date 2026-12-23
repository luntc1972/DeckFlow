using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>Reason the scan was incomplete.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AgentSpellbookScanReason>))]
public enum AgentSpellbookScanReason
{
    /// <summary>A row was malformed.</summary>
    MalformedRow,

    /// <summary>An expected bucket was missing.</summary>
    MissingBucket,

    /// <summary>A row piece was dropped.</summary>
    DroppedPiece,

    /// <summary>A name could not be resolved.</summary>
    UnresolvedName,

    /// <summary>The resolver failed.</summary>
    ResolverFailure,

    /// <summary>The resolved identity was ambiguous.</summary>
    AmbiguousIdentity,

    /// <summary>A name was not bound to a card ID.</summary>
    UnboundName,

    /// <summary>The provider indicated that more results were available on another page.</summary>
    MoreResults,

    /// <summary>The provider response omitted paging information.</summary>
    PaginationUnknown,
}
