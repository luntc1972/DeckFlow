using System.Net;
using System.Text;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Filtering;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge.CardGrounding;
using DeckFlow.Core.Knowledge.Discovery;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using Microsoft.Extensions.Caching.Memory;
using Polly;
using Polly.Registry;
using Polly.Timeout;
using RestSharp;

namespace DeckFlow.Web.Services;

/// <summary>Looks up Commander card choices through Scryfall.</summary>
public sealed class ScryfallCommanderCardFinder : ICommanderCardFinder
{
    private const string SuggestionCachePrefix = "commander-card-finder:";
    private const int SuggestionLimit = 20;
    private const int FallbackLimit = 10;
    private readonly IMemoryCache _cache;
    private readonly ICommanderRulesetProvider _rulesetProvider;
    private readonly IScryfallCardResolver _resolver;
    private readonly Func<RestRequest, CancellationToken, Task<RestResponse<ScryfallSearchResponse>>> _executeAsync;

    internal ScryfallCommanderCardFinder(
        IScryfallRestClientFactory scryfallRestClientFactory,
        ResiliencePipelineProvider<string> pipelineProvider,
        IMemoryCache cache,
        ICommanderRulesetProvider rulesetProvider,
        IScryfallCardResolver resolver,
        RestClient? restClientOverride = null,
        Func<RestRequest, CancellationToken, Task<RestResponse<ScryfallSearchResponse>>>? executeAsyncOverride = null)
    {
        ArgumentNullException.ThrowIfNull(scryfallRestClientFactory);
        ArgumentNullException.ThrowIfNull(pipelineProvider);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(rulesetProvider);
        ArgumentNullException.ThrowIfNull(resolver);

        _cache = cache;
        _rulesetProvider = rulesetProvider;
        _resolver = resolver;
        var pipeline = pipelineProvider.GetPipeline<RestResponse>("scryfall") ?? ResiliencePipeline<RestResponse>.Empty;
        var client = restClientOverride ?? scryfallRestClientFactory.Create();
        _executeAsync = executeAsyncOverride ?? ((request, cancellationToken) =>
            ScryfallThrottle.ExecuteAsync(
                ScryfallEndpoint.Search,
                token => pipeline.ExecuteAsync(
                    async pollyCt => await client.ExecuteAsync<ScryfallSearchResponse>(request, pollyCt).ConfigureAwait(false),
                    token).AsTask(),
                cancellationToken));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GetColorIdentityAsync(
        IReadOnlyList<string> commanderNames, CancellationToken cancellationToken = default)
    {
        var matches = await LookupAsync(commanderNames, requireCardId: false, cancellationToken);
        var identities = new List<IReadOnlyList<string>>();
        foreach (var (name, card, _) in matches)
        {
            if (card?.ColorIdentity is not { } identity)
            {
                throw new InvalidOperationException($"Could not determine the color identity of commander '{name}'.");
            }

            identities.Add(identity);
        }

        return CommanderColorIdentity.Union(identities);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CommanderCardChoice>> SuggestAsync(
        string text, IReadOnlyList<string> colorIdentity, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var searchText = CleanSearchText(text);
        if (searchText.Length < 2)
        {
            return [];
        }

        var colors = CommanderColorIdentity.Union([colorIdentity]);
        var cacheKey = (SuggestionCachePrefix, searchText.ToLowerInvariant(), string.Concat(colors));
        if (_cache.TryGetValue(cacheKey, out IReadOnlyList<CommanderCardChoice>? cached) && cached is not null)
        {
            return cached;
        }

        var pool = DiscoveryQueryBuilder.CommanderPoolClauses(colors, _rulesetProvider.Ruleset.BanRuleset);
        var cards = await SearchSuggestionCardsAsync(pool, searchText, cancellationToken);
        IReadOnlyList<CommanderCardChoice> result = ToChoices(cards);
        _cache.Set(cacheKey, result, TimeSpan.FromMinutes(10));
        return result;
    }

    private async Task<IEnumerable<ScryfallCard>> SearchSuggestionCardsAsync(
        string pool, string searchText, CancellationToken cancellationToken)
    {
        var phraseCards = await SearchCardsAsync($"{pool} name:\"{searchText}\"", cancellationToken);
        if (phraseCards.Count != 0)
        {
            return phraseCards;
        }

        // Scryfall's unquoted name search can match accents that the quoted phrase misses.
        var words = NameWordClauses(searchText);
        if (words.Length == 0)
        {
            return phraseCards;
        }

        var fallbackCards = await SearchCardsAsync($"{pool} {words}", cancellationToken);
        var foldedText = AccentFold.Fold(searchText);
        return fallbackCards.OrderByDescending(card =>
            AccentFold.Fold(card.Name).Contains(foldedText, StringComparison.OrdinalIgnoreCase));
    }

    private static CommanderCardChoice[] ToChoices(IEnumerable<ScryfallCard> cards)
    {
        var choices = new List<CommanderCardChoice>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in cards)
        {
            if (!TryGetCardId(card, out var cardId) ||
                CardGroundingRules.GetCommanderLegality(card.Name, card.Legalities) == false ||
                !seen.Add(card.Name))
            {
                continue;
            }

            choices.Add(new CommanderCardChoice(cardId, card.Name));
            if (choices.Count == SuggestionLimit)
            {
                break;
            }
        }

        return choices.ToArray();
    }

    private async Task<List<ScryfallCard>> SearchCardsAsync(string query, CancellationToken cancellationToken)
    {
        var request = new RestRequest("cards/search", Method.Get);
        request.AddQueryParameter("q", query);
        request.AddQueryParameter("order", "name");
        request.AddQueryParameter("unique", "cards");
        request.AddQueryParameter("include_extras", "false");
        request.AddQueryParameter("include_multilingual", "false");

        var response = await ExecuteAsync(token => _executeAsync(request, token), cancellationToken);
        CheckResponse(response);
        return response.StatusCode == HttpStatusCode.NotFound
            ? []
            : response.Data?.Data ?? throw new HttpRequestException("Scryfall card search returned no data.");
    }

    private static string NameWordClauses(string text)
    {
        var separated = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            separated.Append(Rune.IsLetterOrDigit(rune) || rune.Value is '\'' or '-' ? rune.ToString() : " ");
        }

        return string.Join(" ", separated.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.Trim('\'', '-'))
            .Where(word => word.Length > 0)
            .Select(word => $"name:{word}"));
    }

    /// <inheritdoc />
    public async Task<CommanderCardLookup> ResolveAsync(
        IReadOnlyList<string> names, IReadOnlyList<string> colorIdentity, CancellationToken cancellationToken = default)
    {
        var uniqueNames = names.Where(name => !string.IsNullOrWhiteSpace(name))
            .DistinctBy(name => name.Trim(), StringComparer.OrdinalIgnoreCase).ToArray();
        var matches = await LookupAsync(uniqueNames, requireCardId: true, cancellationToken);
        var colors = CommanderColorIdentity.Union([colorIdentity]).ToHashSet();
        var found = new List<CommanderCardChoice>();
        var rejected = new List<CommanderCardRejection>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, card, wasChecked) in matches)
        {
            if (card is null || !TryGetCardId(card, out var cardId))
            {
                rejected.Add(new(name, wasChecked ? "No card has this name." : "Not checked. Try it again on its own."));
                continue;
            }

            var reason = RejectionReason(card, colors);
            if (reason is not null)
            {
                rejected.Add(new(name, reason));
            }
            else if (seen.Add(card.Name))
            {
                found.Add(new(cardId, card.Name));
            }
        }

        return new CommanderCardLookup(found, rejected);
    }

    private static string? RejectionReason(ScryfallCard card, IReadOnlySet<string> colors)
    {
        if (!CardGroundingRules.IsWithinColorIdentity(card.ColorIdentity, colors))
        {
            return "Outside the commanders' colors.";
        }

        return CardGroundingRules.GetCommanderLegality(card.Name, card.Legalities) switch
        {
            false => "Not legal in Commander.",
            null => "Commander legality is unknown.",
            true => null
        };
    }

    private async Task<List<(string Name, ScryfallCard? Card, bool WasChecked)>> LookupAsync(
        IReadOnlyList<string> names, bool requireCardId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entries = names.Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => new DeckEntry
        {
            Name = name.Trim(),
            NormalizedName = CardNormalizer.Normalize(name),
            Quantity = 1,
            Board = "mainboard"
        }).ToArray();
        var cards = await ScryfallCollectionResolver.ResolveCardsAsync(
            entries, ExecuteCollectionAsync, "Commander card lookup", cancellationToken);
        bool HasRequiredCardId(ScryfallCard card) => !requireCardId || TryGetCardId(card, out _);

        var byName = cards.Where(HasRequiredCardId)
            .SelectMany(card => NameKeys(card.Name).Select(key => (Key: key, Card: card)))
            .ToLookup(entry => WithoutSpaces(entry.Key), entry => entry.Card);
        var matches = new List<(string, ScryfallCard?, bool)>();
        var fallbackCount = 0;
        foreach (var name in names)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidates = byName[WithoutSpaces(FrontKey(name))];
            // Why: Exact matches win when distinct card names differ only in spacing.
            var card = candidates.FirstOrDefault(candidate => MatchesName(name, candidate.Name))
                ?? candidates.FirstOrDefault(candidate => MatchesName(name, candidate.Name, ignoreSpaces: true));
            var fallbackName = SafeName(name);
            var needsFallback = card is null && fallbackName.Length != 0;
            var wasChecked = !needsFallback || fallbackCount < FallbackLimit;
            if (needsFallback && wasChecked)
            {
                fallbackCount++;
                var fallback = await ExecuteAsync(
                    token => _resolver.SearchFallbackCardAsync(fallbackName, token), cancellationToken);
                if (fallback is not null && MatchesName(name, fallback.Name, ignoreSpaces: true) && HasRequiredCardId(fallback))
                {
                    card = fallback;
                }
            }

            matches.Add((name, card, wasChecked));
        }

        return matches;
    }

    private async Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(
        RestRequest request, CancellationToken cancellationToken)
    {
        var response = await ExecuteAsync(token => _resolver.ExecuteCollectionAsync(request, token), cancellationToken);
        CheckResponse(response);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new(request) { StatusCode = HttpStatusCode.OK, Data = new([], null) };
        }

        if (response.Data?.Data is null)
        {
            throw new HttpRequestException("Scryfall card collection returned no data.");
        }

        return response;
    }

    private static async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> execute, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var result = await execute(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception exception) when (exception is TimeoutRejectedException or TimeoutException or IOException or OperationCanceledException)
        {
            throw new HttpRequestException("Scryfall card lookup failed.", exception);
        }
    }

    private static void CheckResponse(RestResponse response)
    {
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return;
        }

        if (response.ErrorException is not null ||
            response.ResponseStatus is ResponseStatus.Error or ResponseStatus.TimedOut or ResponseStatus.Aborted ||
            response.StatusCode is < HttpStatusCode.OK or >= HttpStatusCode.MultipleChoices)
        {
            throw new HttpRequestException(
                $"Scryfall card lookup returned HTTP {(int)response.StatusCode}.", response.ErrorException, response.StatusCode);
        }
    }

    private static bool TryGetCardId(ScryfallCard card, out Guid cardId)
        => Guid.TryParse(card.Id, out cardId) && cardId != Guid.Empty;

    private static string SafeName(string name)
        => name.Replace("\"", string.Empty, StringComparison.Ordinal).Replace("\\", string.Empty, StringComparison.Ordinal).Trim();

    private static string CleanSearchText(string text)
    {
        text = SafeName(text);
        try
        {
            text = text.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            // Keep the text when it contains invalid Unicode.
        }

        return string.Join(" ", text.Replace('’', '\'').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static string FrontKey(string name) => CardNormalizer.Normalize(AccentFold.Fold(name));

    private static string[] Faces(string name) => name.Split([" // ", " / "], StringSplitOptions.None);

    private static string[] NameKeys(string name)
    {
        var faces = Faces(name);
        return faces.Length == 1 ? [FrontKey(faces[0])] : [FrontKey(faces[0]), string.Join(" ", faces.Select(FrontKey))];
    }

    private static string WithoutSpaces(string key) => key.Replace(" ", string.Empty, StringComparison.Ordinal);

    private static bool MatchesName(string typedName, string cardName, bool ignoreSpaces = false)
    {
        string MatchKey(string key) => ignoreSpaces ? WithoutSpaces(key) : key;
        string FaceKey(string face) => MatchKey(FrontKey(face));

        var typedFaces = Faces(typedName);
        return typedFaces.Length == 1
            ? NameKeys(cardName).Select(MatchKey).Contains(FaceKey(typedFaces[0]))
            : typedFaces.Select(FaceKey).SequenceEqual(Faces(cardName).Select(FaceKey));
    }
}
