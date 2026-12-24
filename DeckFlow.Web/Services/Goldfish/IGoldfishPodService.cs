using DeckFlow.Core.Goldfish;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>Loads a Commander deck and simulates games against bracket pods.</summary>
public interface IGoldfishPodService
{
    /// <summary>Runs the requested games for a deck URL or pasted deck list.</summary>
    Task<GoldfishPodResult> RunAsync(string deckSource, GoldfishOptions options, string? commander = null,
        CancellationToken cancellationToken = default);
}
