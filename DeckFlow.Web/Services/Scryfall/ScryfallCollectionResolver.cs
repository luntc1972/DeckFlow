using System.Net;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using RestSharp;

namespace DeckFlow.Web.Services.Scryfall;

/// <summary>
/// Shared Scryfall <c>/cards/collection</c> batch resolver for deck-entry inputs.
/// </summary>
internal static class ScryfallCollectionResolver
{
    /// <summary>
    /// Resolves deck entries to Scryfall cards using the supplied collection request executor.
    /// </summary>
    internal static async Task<IReadOnlyList<ScryfallCard>> ResolveCardsAsync(
        IReadOnlyList<DeckEntry> deckCards,
        Func<RestRequest, CancellationToken, Task<RestResponse<ScryfallCollectionResponse>>> executeCollectionAsync,
        string errorMessageSuffix,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(deckCards);
        ArgumentNullException.ThrowIfNull(executeCollectionAsync);
        ArgumentException.ThrowIfNullOrWhiteSpace(errorMessageSuffix);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<object> identifiers = [];
        foreach (DeckEntry entry in deckCards)
        {
            string? printing = ScryfallCardNameIndex.PrintingKey(entry.SetCode, entry.CollectorNumber);
            string? name = printing is null ? ScryfallCollectionIdentifier.ToFaceIdentifier(entry.Name) : null;
            string key = printing ?? $"name:{name}";
            if (!seen.Add(key))
            {
                continue;
            }

            identifiers.Add(printing is not null
                ? new { set = entry.SetCode, collector_number = entry.CollectorNumber }
                : (object)new { name });
        }

        List<ScryfallCard> resolvedCards = [];
        foreach (List<object> batch in ScryfallBatching.Chunk(identifiers, ScryfallLimits.CollectionBatchSize))
        {
            var request = new RestRequest("cards/collection", Method.Post);
            request.AddJsonBody(new { identifiers = batch.ToArray() });

            var response = await executeCollectionAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode is < HttpStatusCode.OK or >= HttpStatusCode.MultipleChoices || response.Data is null)
            {
                throw new HttpRequestException(
                    $"Scryfall card lookup (cards/collection) returned HTTP {(int)response.StatusCode} during {errorMessageSuffix}",
                    inner: null,
                    statusCode: response.StatusCode);
            }

            resolvedCards.AddRange(response.Data.Data);
        }

        return resolvedCards;
    }
}
