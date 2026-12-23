using System.Text.Json.Serialization;

namespace DeckFlow.Core.Integration;

/// <summary>Reasons an included combo scan can be incomplete.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SpellbookScanFailure>))]
public enum SpellbookScanFailure
{
    /// <summary>An included row has an invalid field.</summary>
    MalformedRow,

    /// <summary>The included bucket is unavailable.</summary>
    MissingBucket,

    /// <summary>An included piece has no usable name.</summary>
    DroppedPiece,

    /// <summary>The resolver returned no mapping and the original name was sent.</summary>
    UnresolvedName,

    /// <summary>Canonical name resolution failed.</summary>
    ResolverFailure,

    /// <summary>An included piece cannot be mapped to a submitted deck entry.</summary>
    UnboundName,

    /// <summary>The provider indicated that more results were available on another page.</summary>
    MoreResults,

    /// <summary>Distinct deck names resolved to the same card ID.</summary>
    AmbiguousIdentity,

    /// <summary>The provider response omitted paging information.</summary>
    PaginationUnknown,
}
