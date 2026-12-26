using DeckFlow.Core.Goldfish;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>A four-deck simulation report and warnings from preparing its decks.</summary>
/// <param name="Report">Results in seat order.</param>
/// <param name="Warnings">Preparation and reading warnings.</param>
public sealed record GoldfishTableResult(TableReport Report, IReadOnlyList<string> Warnings);
