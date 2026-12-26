using System.Text.Json.Serialization;

namespace DeckFlow.Core.Goldfish;

/// <summary>Results associated with an own card being early against a threat.</summary>
/// <param name="CardName">Name of the own card.</param>
/// <param name="Difference">How much smaller (positive) or larger (negative) the opposing card's cost is in games where the own card was early.</param>
/// <param name="Margin">Margin of error on the difference.</param>
/// <param name="EarlyWinRate">Win rate when both cards are early.</param>
/// <param name="OtherWinRate">Win rate when the threat is early and the own card is not.</param>
public sealed record TableThreatOwnCard(
    string CardName,
    double Difference,
    double Margin,
    double EarlyWinRate,
    double OtherWinRate)
{
    /// <summary>Whether the card has an approximate reading.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Simplified { get; init; }
}
