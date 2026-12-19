using System.Text.Json.Serialization;

namespace DeckFlow.Core.Manabase;

/// <summary>Identifies the Commander bracket scale used by baseline rows or a stored session.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ManabaseBaselineScale>))]
public enum ManabaseBaselineScale
{
    /// <summary>The scale with rows 2 through 5, where row 5 represents cEDH.</summary>
    Old = 0,

    /// <summary>The December 2026 scale with tiers 1 through 5 and separate cEDH intent.</summary>
    December2026 = 1
}
