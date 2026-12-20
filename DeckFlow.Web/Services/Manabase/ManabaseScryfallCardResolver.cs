using System.Net;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Web.Services.Scryfall;
using CoreScryfallCollectionIdentifier = DeckFlow.Core.Normalization.ScryfallCollectionIdentifier;

namespace DeckFlow.Web.Services.Manabase;

/// <summary>
/// Web adapter for <see cref="IManabaseCardResolver"/>: batches deck entries through the Scryfall
/// collection protocol, applies the shared printing/name cache, and maps raw Scryfall cards to the
/// Core <see cref="ScryfallCardData"/> shape. HTTP, retries and caching stay in Web.
/// </summary>
internal sealed class ManabaseScryfallCardResolver : IManabaseCardResolver
{
    // Why: ScryfallCardNameIndex precedence bands, declared together so the whole ladder is
    // readable in one place. Only this class knows how much to trust each card. The bands sit ABOVE
    // the index's default priority of 0 on purpose: a caller that states nothing must lose to every
    // caller that does, so a future bare Add() cannot silently outrank a paired card.
    //   paired to a submission  strongest -- earliest deck position wins
    //   name-search repair      weaker -- the search may return a different printing than the batch
    //   unpaired returned card  weakest -- matched no submission uniquely
    //   (index default, 0)      no stated preference
    private const int UnpairedPriority = 1;

    // Why: earliest deck position wins, so the priority falls as the position rises. Subtracting
    // from int.MaxValue keeps every paired card above the two sentinel bands for any real deck.
    private static int PairedPriority(int globalPosition) => int.MaxValue - globalPosition;

    private readonly IScryfallCardResolver _scryfallCardResolver;
    private readonly IScryfallCollectionProtocol _collectionProtocol;
    private readonly ScryfallCollectionCardCache? _collectionCardCache;

    /// <summary>Creates the adapter over the existing Scryfall resolver, protocol and cache.</summary>
    /// <param name="scryfallCardResolver">Single-name and search-fallback resolver.</param>
    /// <param name="collectionProtocol">Collection transport; defaults to one over <paramref name="scryfallCardResolver"/>.</param>
    /// <param name="collectionCardCache">Optional shared printing/name cache.</param>
    public ManabaseScryfallCardResolver(
        IScryfallCardResolver scryfallCardResolver,
        IScryfallCollectionProtocol? collectionProtocol = null,
        ScryfallCollectionCardCache? collectionCardCache = null)
    {
        ArgumentNullException.ThrowIfNull(scryfallCardResolver);

        _scryfallCardResolver = scryfallCardResolver;
        _collectionProtocol = collectionProtocol ?? new ScryfallCollectionProtocol(scryfallCardResolver);
        _collectionCardCache = collectionCardCache;
    }

    // Batch-resolve the deck's cards through Scryfall's collection endpoint, preferring an exact
    // printing (set + collector number) so alternate / flavor names still resolve.
    /// <inheritdoc />
    public async Task<ScryfallCardNameIndex> ResolveCardsAsync(
        IReadOnlyList<DeckEntry> deckCards,
        CancellationToken cancellationToken = default)
    {
        // Distinct identifiers: printing key when known, else a name key.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var identifiers = new List<(string? SetCode, string? CollectorNumber, string? Name)>();
        foreach (DeckEntry entry in deckCards)
        {
            string? printing = ScryfallCardNameIndex.PrintingKey(entry.SetCode, entry.CollectorNumber);
            string? normalizedName = printing is null
                ? CoreScryfallCollectionIdentifier.ToFaceIdentifier(entry.Name)
                : null;
            string key = printing ?? $"name:{normalizedName}";
            if (!seen.Add(key))
            {
                continue;
            }

            identifiers.Add(printing is not null
                ? (entry.SetCode, entry.CollectorNumber, null)
                : (null, null, normalizedName));
        }

        var identifiersToSubmit = new List<(string? SetCode, string? CollectorNumber, string? Name, int GlobalPosition)>(identifiers.Count);
        var positionedCards = new List<(ScryfallCard Card, int GlobalPosition)>(identifiers.Count);
        for (int globalPosition = 0; globalPosition < identifiers.Count; globalPosition++)
        {
            var identifier = identifiers[globalPosition];
            ScryfallCard? cachedCard = null;
            bool cached = identifier.Name is not null
                ? _collectionCardCache?.TryGetName(identifier.Name, out cachedCard) == true
                : _collectionCardCache?.TryGetPrinting(identifier.SetCode!, identifier.CollectorNumber!, out cachedCard) == true;
            if (cached)
            {
                if (cachedCard is not null)
                {
                    positionedCards.Add((cachedCard, globalPosition));
                }

                continue;
            }

            identifiersToSubmit.Add((identifier.SetCode, identifier.CollectorNumber, identifier.Name, globalPosition));
        }

        var unpairedCards = new List<ScryfallCard>();
        foreach (var batch in identifiersToSubmit.Chunk(ScryfallLimits.CollectionBatchSize))
        {
            var positionedReturnedCards = new Dictionary<int, int>();
            var request = new ScryfallCollectionProtocolRequest(batch.Select(identifier => identifier.Name is null
                ? ScryfallCollectionNameIdentifier.ForPrinting(identifier.SetCode!, identifier.CollectorNumber!)
                : ScryfallCollectionNameIdentifier.ForName(identifier.Name!)).ToArray());

            ScryfallCollectionProtocolResponse response =
                await _collectionProtocol.ResolveAsync(request, cancellationToken).ConfigureAwait(false);

            if (response.StatusCode is < HttpStatusCode.OK or >= HttpStatusCode.MultipleChoices || !response.HasPayload)
            {
                throw new HttpRequestException(
                    $"Scryfall card lookup (cards/collection) returned HTTP {(int)response.StatusCode} during mana-base analysis.",
                    inner: null,
                    statusCode: response.StatusCode);
            }

            var returnedCards = response.Cards.Select((card, cardIndex) => (Card: card, CardIndex: cardIndex)).ToList();
            var pairedCardIndexes = new HashSet<int>();
            foreach (var submission in batch.Where(identifier => identifier.Name is null))
            {
                var matchingCards = returnedCards.Where(card => string.Equals(card.Card.SetCode, submission.SetCode, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(card.Card.CollectorNumber, submission.CollectorNumber, StringComparison.OrdinalIgnoreCase)).ToArray();
                // Why: the seen de-dup guarantees submission uniqueness, so only returned-card ambiguity is live.
                if (matchingCards.Length == 1)
                {
                    _collectionCardCache?.SetPrintingPositive(submission.SetCode!, submission.CollectorNumber!, matchingCards[0].Card);
                    pairedCardIndexes.Add(matchingCards[0].CardIndex);
                    positionedReturnedCards.Add(matchingCards[0].CardIndex, submission.GlobalPosition);
                }
            }

            foreach (var submission in batch.Where(identifier => identifier.Name is not null))
            {
                var matchingCards = returnedCards.Where(card => !pairedCardIndexes.Contains(card.CardIndex)
                    && string.Equals(CoreScryfallCollectionIdentifier.ToFaceIdentifier(card.Card.Name), submission.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
                // Why: the seen de-dup guarantees submission uniqueness, so only returned-card ambiguity is live.
                if (matchingCards.Length == 1)
                {
                    _collectionCardCache?.SetNamePositive(submission.Name!, matchingCards[0].Card);
                    positionedReturnedCards.Add(matchingCards[0].CardIndex, submission.GlobalPosition);
                }
                else if (response.NotFound.Any(notFound => string.Equals(notFound.Name, submission.Name, StringComparison.Ordinal)))
                {
                    _collectionCardCache?.SetNameCollectionMiss(submission.Name!);
                }
            }

            foreach (var positionedCard in positionedReturnedCards)
            {
                positionedCards.Add((returnedCards[positionedCard.Key].Card, positionedCard.Value));
            }

            unpairedCards.AddRange(returnedCards.Where(card => !positionedReturnedCards.ContainsKey(card.CardIndex)).Select(card => card.Card));
        }

        // Why: precedence is now stated per card rather than implied by call order, so neither the
        // order of these loops nor chunk membership (which shifts with cache warmth) can change the
        // winner. The index resolves collisions from the priorities below.
        var index = new ScryfallCardNameIndex();
        foreach (var (card, globalPosition) in positionedCards)
        {
            index.Add(ScryfallCardDataMapper.ToCardData(card), priority: PairedPriority(globalPosition));
        }

        foreach (var card in unpairedCards)
        {
            index.Add(ScryfallCardDataMapper.ToCardData(card), priority: UnpairedPriority);
        }

        return index;
    }

    /// <inheritdoc />
    public async Task<ScryfallCardData?> ResolveCardAsync(string cardName, CancellationToken cancellationToken = default)
    {
        // The single-name Scryfall resolve (collection lookup + exact-name fallback) lives on the
        // resolver; this adapter only maps the result into its ScryfallCardData shape.
        ScryfallCard? card = await _scryfallCardResolver.ResolveSingleAsync(cardName, cancellationToken).ConfigureAwait(false);
        return card is null ? null : ScryfallCardDataMapper.ToCardData(card);
    }

    /// <inheritdoc />
    public async Task<ScryfallCardData?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken = default)
    {
        ScryfallCard? card = await _scryfallCardResolver.SearchFallbackCardAsync(cardName, cancellationToken).ConfigureAwait(false);
        return card is null ? null : ScryfallCardDataMapper.ToCardData(card);
    }
}
