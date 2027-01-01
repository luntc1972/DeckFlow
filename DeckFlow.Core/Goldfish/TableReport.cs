using System.Text.Json.Serialization;
using static System.FormattableString;

namespace DeckFlow.Core.Goldfish;

/// <summary>Results of the four-seat goldfish simulation.</summary>
/// <param name="Games">Number of games simulated.</param>
/// <param name="Seats">Results in input deck order.</param>
/// <param name="NoResultShare">Share of games with no winner.</param>
/// <param name="MedianFinalRound">Median final round across all games.</param>
public sealed record TableReport(int Games, IReadOnlyList<SeatResult> Seats, double NoResultShare, double MedianFinalRound)
{
    /// <summary>Digest of the effective card rule selection.</summary>
    public string CardRulesHash { get; init; } = GoldfishCardRules.Default.Hash;

    /// <summary>Resolved rule ownership and printed lines for this table.</summary>
    public IReadOnlyList<string> CardRulesDetails { get; init; } = [];

    /// <summary>Digest of the selected readings file, if enabled.</summary>
    public string? ReadingsHash { get; init; }

    /// <summary>Seed used for the table run.</summary>
    public int Seed { get; init; }

    /// <summary>Share of all games drawn by a mandatory loop, included in NoResultShare.</summary>
    public double ForcedLoopDrawShare { get; init; }

    /// <summary>Threat analysis in seat order, when requested.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TableThreatSeat>? Threats { get; init; }

    /// <summary>Context for win rates, reading coverage, and overlapping intervals.</summary>
    [JsonPropertyOrder(-1)]
    public IReadOnlyList<string> Notes
    {
        get
        {
            var notes = new List<string> { "25% is an even share." };
            if (Seats.Count == TableSimulator.SeatCount)
            {
                SeatResult best = Seats.MaxBy(PlayedShare)!;
                SeatResult least = Seats.MinBy(PlayedShare)!;
                double bestShare = PlayedShare(best);
                double leastShare = PlayedShare(least);
                if ((decimal)bestShare - (decimal)leastShare >= 0.15m)
                {
                    string coverage = best.ApproximateCoverage?.ApproximateCopies is not null
                        || least.ApproximateCoverage?.ApproximateCopies is not null ? "read or simplified" : "read";
                    notes.Add(
                        Invariant($"Deck {best.Position} ({best.Name}) is {bestShare:0.0%} {coverage} and ") +
                        Invariant($"Deck {least.Position} ({least.Name}) is {leastShare:0.0%} {coverage}, so the result favors ") +
                        $"Deck {best.Position} because cards the simulator cannot read do nothing, and --ai-brief lists the cards to read.");
                }
            }

            for (int i = 0; i < Seats.Count; i++)
            {
                for (int j = i + 1; j < Seats.Count; j++)
                {
                    if (Seats[i].WinRateLower95 <= Seats[j].WinRateUpper95 && Seats[j].WinRateLower95 <= Seats[i].WinRateUpper95)
                    {
                        notes.Add($"The run does not separate decks {i + 1} and {j + 1} because their intervals overlap.");
                    }
                }
            }

            return notes.AsReadOnly();
        }
    }

    /// <summary>Calculates the proportion of a seat's reviewed cards that appeared in play.</summary>
    private static double PlayedShare(SeatResult seat) =>
        seat.ApproximateCoverage is { ApproximateCopies: int simplified } coverage
            ? (double)(coverage.FullCopies + simplified) / coverage.NonlandCopies
            : seat.ReadShare;
}
