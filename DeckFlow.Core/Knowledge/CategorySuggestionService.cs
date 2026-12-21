using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Models;
using DeckFlow.Core.Parsing;
using DeckFlow.Core.Reporting;

namespace DeckFlow.Core.Knowledge;

/// <summary>
/// Default implementation of <see cref="ICategorySuggestionService"/>.
/// </summary>
public sealed class CategorySuggestionService : ICategorySuggestionService
{
    private readonly ICategoryKnowledgeReader _knowledgeStore;
    private readonly ICategoryObservationWriter _observationWriter;
    private readonly ArchidektParser _archidektParser;
    private readonly IArchidektDeckImporter _archidektImporter;
    private readonly IScryfallTaggerLookupService _taggerService;
    private readonly IEdhrecCardLookup _edhrecCardLookup;

    /// <summary>
    /// Initializes a new instance of <see cref="CategorySuggestionService"/>.
    /// </summary>
    public CategorySuggestionService(
        ICategoryKnowledgeReader knowledgeStore,
        ICategoryObservationWriter observationWriter,
        ArchidektParser archidektParser,
        IArchidektDeckImporter archidektImporter,
        IScryfallTaggerLookupService taggerService,
        IEdhrecCardLookup edhrecCardLookup)
    {
        _knowledgeStore = knowledgeStore;
        _observationWriter = observationWriter;
        _archidektParser = archidektParser;
        _archidektImporter = archidektImporter;
        _taggerService = taggerService;
        _edhrecCardLookup = edhrecCardLookup;
    }

    /// <inheritdoc />
    public async Task<CategorySuggestionResult> SuggestAsync(CategorySuggestionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.CardName))
        {
            throw new ArgumentException("Card name is required.", nameof(request));
        }

        if (request.Mode == CategorySuggestionMode.ReferenceDeck && !HasSuggestionInput(request))
        {
            throw new InvalidOperationException(request.ArchidektInputSource == DeckInputSource.PublicUrl
                ? "An Archidekt deck URL is required."
                : "Archidekt text is required.");
        }

        var cardName = request.CardName.Trim();
        var mode = request.Mode;
        var runAll = mode == CategorySuggestionMode.All;

        var runReferencePath = mode == CategorySuggestionMode.ReferenceDeck;

        var exactCategories = runReferencePath
            ? CategorySuggestionReporter.SuggestCategories(await LoadReferenceEntriesAsync(request, cancellationToken), cardName)
            : Array.Empty<string>();

        var taggerCategories = mode == CategorySuggestionMode.ScryfallTagger || runAll
            ? await _taggerService.LookupOracleTagsAsync(cardName, cancellationToken)
            : Array.Empty<string>();

        var runCachedPath = mode == CategorySuggestionMode.CachedData || runAll;

        var inferredCategories = runCachedPath
            ? await _knowledgeStore.GetCategoriesAsync(cardName, cancellationToken)
            : Array.Empty<string>();

        var categoryDeckCounts = runCachedPath
            ? await _knowledgeStore.GetCategoryDeckCountsAsync(cardName, cancellationToken)
            : new Dictionary<string, int>(StringComparer.Ordinal);

        var cardTotals = runCachedPath
            ? await _knowledgeStore.GetCardDeckTotalsAsync(cardName, cancellationToken: cancellationToken)
            : CardDeckTotals.Empty;

        var edhrecCategories = runCachedPath && exactCategories.Count == 0 && inferredCategories.Count == 0 && taggerCategories.Count == 0
            ? await _edhrecCardLookup.LookupCategoriesAsync(cardName, cancellationToken)
            : Array.Empty<string>();

        if (edhrecCategories.Count > 0)
        {
            await _observationWriter.PersistObservedCategoriesAsync("edhrec", cardName, edhrecCategories, cancellationToken: cancellationToken);
        }

        var usedSources = new List<string>();
        if (exactCategories.Count > 0)
        {
            usedSources.Add("reference deck");
        }

        if (taggerCategories.Count > 0)
        {
            usedSources.Add("Scryfall Tagger");
        }

        if (inferredCategories.Count > 0)
        {
            usedSources.Add("cached store");
        }

        if (edhrecCategories.Count > 0)
        {
            usedSources.Add("EDHREC");
        }

        var nothingFound = exactCategories.Count == 0 && inferredCategories.Count == 0 && edhrecCategories.Count == 0 && taggerCategories.Count == 0;

        return new CategorySuggestionResult(
            cardName,
            exactCategories,
            inferredCategories,
            edhrecCategories,
            taggerCategories,
            categoryDeckCounts,
            cardTotals,
            usedSources,
            nothingFound);
    }

    /// <summary>
    /// Determines whether the request contains the deck input needed for reference-deck mode.
    /// </summary>
    /// <param name="request">Suggestion request to validate.</param>
    private static bool HasSuggestionInput(CategorySuggestionRequest request)
        => request.ArchidektInputSource == DeckInputSource.PublicUrl
            ? !string.IsNullOrWhiteSpace(request.ArchidektUrl)
            : !string.IsNullOrWhiteSpace(request.ArchidektText);

    /// <summary>
    /// Loads the reference deck entries from either a public URL or pasted deck text.
    /// </summary>
    /// <param name="request">Suggestion request with the reference deck input.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The parsed reference deck entries.</returns>
    private async Task<List<DeckEntry>> LoadReferenceEntriesAsync(CategorySuggestionRequest request, CancellationToken cancellationToken)
    {
        if (request.ArchidektInputSource == DeckInputSource.PublicUrl)
        {
            return await _archidektImporter.ImportAsync(request.ArchidektUrl, cancellationToken);
        }

        return _archidektParser.ParseText(request.ArchidektText);
    }
}
