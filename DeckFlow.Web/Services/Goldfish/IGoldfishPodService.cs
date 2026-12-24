using DeckFlow.Core.Goldfish;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>Loads a Commander deck and simulates games against bracket pods.</summary>
public interface IGoldfishPodService
{
    /// <summary>Loads and profiles a deck and its combos before simulation.</summary>
    Task<GoldfishPreparedDeck> PrepareAsync(string deckSource, string? commander = null, CancellationToken cancellationToken = default);

    /// <summary>Runs the requested games for a deck URL or pasted deck list.</summary>
    Task<GoldfishPodResult> RunAsync(string deckSource, GoldfishOptions options, string? commander = null,
        CancellationToken cancellationToken = default, GoldfishReadingResult? readings = null);

    /// <summary>Runs the requested games using a prepared deck and optional validated readings.</summary>
    Task<GoldfishPodResult> RunAsync(GoldfishPreparedDeck prepared, GoldfishOptions options,
        CancellationToken cancellationToken = default, GoldfishReadingResult? readings = null);
}
