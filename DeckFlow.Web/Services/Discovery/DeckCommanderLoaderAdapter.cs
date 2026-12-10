using DeckFlow.Core.Loading;

namespace DeckFlow.Web.Services.Discovery;

/// <summary>Exposes commander deck loading through the host's shared deck loader.</summary>
internal sealed class DeckCommanderLoaderAdapter(IDeckEntryLoader loader) : IDeckCommanderLoader
{
    public Task<DeckSourceLoadResult> LoadFromSourceAsync(
        string deckSource,
        UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized,
        CancellationToken cancellationToken = default)
        => loader.LoadFromSourceAsync(deckSource, unrecognizedBehavior, cancellationToken);
}
