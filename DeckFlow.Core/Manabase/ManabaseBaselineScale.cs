using System.Text.Json.Serialization;

namespace DeckFlow.Core.Manabase;

[JsonConverter(typeof(JsonStringEnumConverter<ManabaseBaselineScale>))]
public enum ManabaseBaselineScale
{
    Old = 0,
    December2026 = 1
}
