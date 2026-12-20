using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Web.Services.Scryfall;

namespace DeckFlow.Web.Services.Discovery;

/// <summary>Exposes commander search through the host's shared card resolver.</summary>
internal sealed class CommanderCardSearchAdapter(IScryfallCardResolver resolver) : ICommanderCardSearch
{
    public Task<IReadOnlyList<ScryfallCard>?> SearchFallbackCardsAsync(
        IReadOnlyList<string> cardNames, CancellationToken cancellationToken)
        => resolver.SearchFallbackCardsAsync(cardNames, cancellationToken);
}
