using System.Text.Json.Serialization;

namespace DeckFlow.Core.Goldfish;

/// <summary>Results from paired games for an opposing card.</summary>
/// <param name="CardName">Name of the opposing card.</param>
/// <param name="Owner">One-based position of the opposing deck.</param>
/// <param name="Loss">Share of wins lost when the opposing card is early.</param>
/// <param name="Margin">Margin of error on the loss.</param>
/// <param name="EarlyWinRate">Win rate with the opposing card placed early.</param>
/// <param name="OtherWinRate">Win rate with the opposing card placed late.</param>
/// <param name="PairsUsed">Number of usable game pairs.</param>
/// <param name="OwnCards">Own cards associated with better or worse results.</param>
public sealed record TableConfirmedThreat(
    string CardName,
    int Owner,
    double Loss,
    double Margin,
    double EarlyWinRate,
    double OtherWinRate,
    int PairsUsed,
    IReadOnlyList<TableThreatOwnCard> OwnCards)
{
    /// <summary>Whether the card has an approximate reading.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Simplified { get; init; }
}
