using DeckFlow.Core.Goldfish;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>Loads a Commander deck and simulates games against bracket pods.</summary>
public interface IGoldfishPodService
{
    /// <summary>Loads and profiles a deck and its combos before simulation.</summary>
    Task<GoldfishPreparedDeck> PrepareAsync(string deckSource, string? commander = null, CancellationToken cancellationToken = default, GoldfishCardRules? cardRules = null);

    /// <summary>Prepares the four deck lists in seat order.</summary>
    Task<IReadOnlyList<GoldfishPreparedDeck>> PrepareTableAsync(IReadOnlyList<string> deckSources, CancellationToken cancellationToken = default, GoldfishCardRules? cardRules = null);

    /// <summary>Simulates the prepared decks in seat order.</summary>
    Task<GoldfishTableResult> RunTableAsync(IReadOnlyList<GoldfishPreparedDeck> prepared, TableOptions options,
        CancellationToken cancellationToken = default, IReadOnlyList<GoldfishReadingResult>? readings = null);

    /// <summary>Runs the requested games for a deck URL or pasted deck list.</summary>
    Task<GoldfishPodResult> RunAsync(string deckSource, GoldfishOptions options, string? commander = null,
        CancellationToken cancellationToken = default, GoldfishReadingResult? readings = null, GoldfishCardRules? cardRules = null);

    /// <summary>Runs the requested games using a prepared deck and optional validated readings.</summary>
    Task<GoldfishPodResult> RunAsync(GoldfishPreparedDeck prepared, GoldfishOptions options,
        CancellationToken cancellationToken = default, GoldfishReadingResult? readings = null);
}
