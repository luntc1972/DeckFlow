using System.Text.Json.Serialization;

namespace DeckFlow.Core.Integration;

/// <summary>Completeness of the included combo scan.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SpellbookScanState>))]
public enum SpellbookScanState
{
    /// <summary>The scan completed without gaps.</summary>
    Complete,

    /// <summary>The scan encountered one or more gaps.</summary>
    Incomplete,
}
