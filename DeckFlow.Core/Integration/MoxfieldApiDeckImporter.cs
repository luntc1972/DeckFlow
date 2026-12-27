using System.Net;
using System.Text.Json;
using RestSharp;
using Polly.CircuitBreaker;
using Polly.Registry;
using Polly.Timeout;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;

namespace DeckFlow.Core.Integration;

/// <summary>
/// Fetches and parses a Moxfield deck from the Moxfield v3 API with Commander Spellbook proxy fallback.
/// </summary>
public sealed class MoxfieldApiDeckImporter : IMoxfieldDeckImporter
{
    private readonly RestClient _restClient;
    private readonly ResiliencePipelineProvider<string> _pipelineProvider;
    private readonly Func<RestRequest, CancellationToken, Task<RestResponse>> _executeAsync;

    /// <summary>
    /// Initializes a new instance with an optional RestClient instance.
    /// </summary>
    /// <param name="pipelineProvider">Provider for the named HTTP resilience pipelines.</param>
    /// <param name="restClient">Client used for HTTP requests (tests can override).</param>
    /// <param name="executeAsync">Optional request executor delegate used to override HTTP execution in tests.</param>
    public MoxfieldApiDeckImporter(
        ResiliencePipelineProvider<string> pipelineProvider,
        RestClient? restClient = null,
        Func<RestRequest, CancellationToken, Task<RestResponse>>? executeAsync = null)
    {
        _pipelineProvider = pipelineProvider ?? throw new ArgumentNullException(nameof(pipelineProvider));
        _restClient = restClient ?? new RestClient(new RestClientOptions
        {
            ThrowOnAnyError = false,
        });
        _executeAsync = executeAsync ?? ((request, cancellationToken) => _restClient.ExecuteAsync(request, cancellationToken));
    }

    /// <summary>
    /// Imports the requested Moxfield deck and returns deck entries with categories.
    /// When Moxfield rejects the request (typical on cloud IPs), falls back to Commander
    /// Spellbook's public card-list-from-url endpoint.
    /// </summary>
    /// <param name="urlOrDeckId">Moxfield deck URL or deck identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The imported deck entries.</returns>
    public async Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
    {
        var result = await ImportWithSourceAsync(urlOrDeckId, cancellationToken).ConfigureAwait(false);
        return result.Entries;
    }

    /// <inheritdoc />
    public async Task<MoxfieldImportResult> ImportWithSourceAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
    {
        if (!MoxfieldApiUrl.TryGetDeckId(urlOrDeckId, out var deckId))
        {
            throw new DeckInputException($"Unable to determine Moxfield deck id from: {urlOrDeckId}");
        }

        try
        {
            return await FetchDirectAsync(deckId, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException httpException) when (IsCloudEdgeBlock(httpException))
        {
            var entries = await FetchViaCommanderSpellbookAsync(urlOrDeckId, deckId, cancellationToken).ConfigureAwait(false);
            var statusCode = httpException.StatusCode is null ? "an error" : $"HTTP {(int)httpException.StatusCode.Value}";
            var notice =
                $"Loaded this deck through the Commander Spellbook fallback because Moxfield returned {statusCode} to our server. " +
                "Card printings, set codes, collector numbers, author tags/categories, and maybeboard/sideboard entries are not available through the fallback. " +
                "For full deck metadata, copy the Moxfield deck export text from the Moxfield site and paste it into the deck input instead.";
            return new MoxfieldImportResult(entries, MoxfieldImportSource.CommanderSpellbookFallback, notice);
        }
    }

    private async Task<MoxfieldImportResult> FetchDirectAsync(string deckId, CancellationToken cancellationToken)
    {
        var request = new RestRequest(MoxfieldApiUrl.BuildDeckApiUri(deckId), Method.Get);
        request.AddHeader("User-Agent", MoxfieldApiUrl.BrowserUserAgent);
        request.AddHeader("Accept", MoxfieldApiUrl.Accept);
        request.AddHeader("Referer", MoxfieldApiUrl.Referer);
        request.AddHeader("Accept-Language", MoxfieldApiUrl.AcceptLanguage);

        var response = await ExecuteRequestAsync("moxfield", request, cancellationToken);
        var body = response.Content ?? string.Empty;
        if (!response.IsSuccessful)
        {
            throw new HttpRequestException(
                $"Moxfield API deck {deckId} returned {(int)response.StatusCode} {response.StatusDescription}: {body[..Math.Min(body.Length, 500)]}",
                inner: null,
                statusCode: response.StatusCode);
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        var authorTags = ReadAuthorTags(root);
        var entries = new List<DeckEntry>();

        AddBoardEntries(root, "commanders", "commander", authorTags, entries);
        AddBoardEntries(root, "mainboard", "mainboard", authorTags, entries);
        AddBoardEntries(root, "maybeboard", "maybeboard", authorTags, entries);
        AddBoardEntries(root, "sideboard", "sideboard", authorTags, entries);

        var detectedCompanionName = ReadFirstCompanionName(root);
        var deckName = DeckNameReader.Read(root);
        return new MoxfieldImportResult(entries, MoxfieldImportSource.Direct, DetectedCompanionName: detectedCompanionName)
        {
            DeckName = deckName,
        };
    }

    private async Task<List<DeckEntry>> FetchViaCommanderSpellbookAsync(string originalUrl, string deckId, CancellationToken cancellationToken)
    {
        var moxfieldUrl = $"https://moxfield.com/decks/{deckId}";

        var request = new RestRequest("https://backend.commanderspellbook.com/card-list-from-url", Method.Get);
        request.AddQueryParameter("url", moxfieldUrl);
        request.AddHeader("User-Agent", "DeckFlow/1.0 (+https://github.com/luntc1972/DeckFlow)");
        request.AddHeader("Accept", "application/json");

        var response = await ExecuteRequestAsync("moxfield-fallback", request, cancellationToken);
        var body = response.Content ?? string.Empty;
        if (!response.IsSuccessful)
        {
            throw new HttpRequestException(
                $"Moxfield API deck {deckId} was blocked and the Commander Spellbook fallback also failed with {(int)response.StatusCode}.",
                inner: null,
                statusCode: response.StatusCode);
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        var entries = new List<DeckEntry>();
        AddSpellbookEntries(root, "commanders", "commander", entries);
        AddSpellbookEntries(root, "main", "mainboard", entries);
        return entries;
    }

    private async Task<RestResponse> ExecuteRequestAsync(string pipelineName, RestRequest request, CancellationToken cancellationToken)
    {
        var pipeline = _pipelineProvider.GetPipeline<RestResponse>(pipelineName);
        try
        {
            var response = await pipeline.ExecuteAsync(
                async token => await _executeAsync(request, token).ConfigureAwait(false),
                cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return response;
        }
        catch (Exception exception) when (exception is TimeoutRejectedException or BrokenCircuitException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new HttpRequestException($"HTTP pipeline {pipelineName} failed.", exception);
        }
    }

    private static bool IsCloudEdgeBlock(HttpRequestException exception)
    {
        var code = (int?)exception.StatusCode;
        if (code is null) return false;
        // Cloudflare-style blocks and 5xx failures the fallback might tolerate.
        return code.Value is 401 or 403 or 429 or 451 or >= 500 and <= 599;
    }

    private static void AddSpellbookEntries(JsonElement root, string propertyName, string board, List<DeckEntry> entries)
    {
        if (!root.TryGetProperty(propertyName, out var list) || list.ValueKind != JsonValueKind.Array) return;

        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            if (!item.TryGetProperty("card", out var cardProp) || cardProp.ValueKind != JsonValueKind.String) continue;
            var name = cardProp.GetString();
            if (string.IsNullOrWhiteSpace(name)) continue;

            var quantity = item.TryGetProperty("quantity", out var qtyProp) && qtyProp.ValueKind == JsonValueKind.Number
                ? qtyProp.GetInt32()
                : 1;
            if (quantity == 0) continue;

            entries.Add(new DeckEntry
            {
                Name = name,
                NormalizedName = CardNormalizer.Normalize(name),
                Quantity = quantity,
                Board = board,
                SetCode = null,
                CollectorNumber = null,
                Category = null,
                IsFoil = false,
            });
        }
    }

    /// <summary>
    /// Reads any author-supplied tags that may be attached to cards.
    /// </summary>
    /// <param name="root">Root JSON element representing the deck payload.</param>
    private static Dictionary<string, string[]> ReadAuthorTags(JsonElement root)
    {
        var tags = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        if (!root.TryGetProperty("authorTags", out var authorTagsElement) || authorTagsElement.ValueKind != JsonValueKind.Object)
        {
            return tags;
        }

        foreach (var property in authorTagsElement.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            tags[property.Name] = property.Value.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString()!)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .ToArray();
        }

        return tags;
    }

    /// <summary>
    /// Adds entries for the specified board section (commanders/main/side/maybe).
    /// </summary>
    /// <param name="root">Root JSON element representing the deck payload.</param>
    /// <param name="propertyName">JSON property for the desired board.</param>
    /// <param name="board">Target board label.</param>
    /// <param name="authorTags">Mapped author tags by card name.</param>
    /// <param name="entries">Accumulator for parsed entries.</param>
    private static void AddBoardEntries(JsonElement root, string propertyName, string board, Dictionary<string, string[]> authorTags, List<DeckEntry> entries)
    {
        if (!TryGetBoardCardsElement(root, propertyName, out var boardElement))
        {
            return;
        }

        foreach (var property in boardElement.EnumerateObject())
        {
            var entry = property.Value;
            var quantity = entry.GetProperty("quantity").GetInt32();
            if (quantity == 0)
            {
                continue;
            }

            var card = entry.GetProperty("card");
            var name = card.GetProperty("name").GetString() ?? property.Name;
            authorTags.TryGetValue(name, out var labels);
            var category = labels is { Length: > 0 } ? string.Join(",", labels) : null;

            entries.Add(new DeckEntry
            {
                Name = name,
                NormalizedName = CardNormalizer.Normalize(name),
                Quantity = quantity,
                Board = board,
                SetCode = card.TryGetProperty("set", out var setElement) ? setElement.GetString() : null,
                CollectorNumber = card.TryGetProperty("cn", out var cnElement) ? cnElement.GetString()?.Replace("★", string.Empty, StringComparison.Ordinal) : null,
                Category = string.IsNullOrWhiteSpace(category) ? (board == "maybeboard" ? "Maybeboard" : null) : category,
                CategoryLabels = labels is { Length: > 0 } ? labels : board == "maybeboard" ? ["Maybeboard"] : null,
                IsFoil = entry.TryGetProperty("isFoil", out var foilElement) && foilElement.ValueKind == JsonValueKind.True,
            });
        }
    }

    private static string? ReadFirstCompanionName(JsonElement root)
    {
        if (!TryGetBoardCardsElement(root, "companions", out var companionsElement))
        {
            return null;
        }

        foreach (var property in companionsElement.EnumerateObject())
        {
            if (!property.Value.TryGetProperty("card", out var cardElement) || cardElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (!cardElement.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            return SanitizeDetectedName(nameElement.GetString());
        }

        return null;
    }

    private static bool TryGetBoardCardsElement(JsonElement root, string boardName, out JsonElement cardsElement)
    {
        cardsElement = default;
        if (!root.TryGetProperty("boards", out var boardsElement) || boardsElement.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (!boardsElement.TryGetProperty(boardName, out var boardElement) || boardElement.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (!boardElement.TryGetProperty("cards", out cardsElement) || cardsElement.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        return true;
    }

    private static string? SanitizeDetectedName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var trimmedName = name.Trim();
        return trimmedName.Length <= 200 ? trimmedName : trimmedName[..200];
    }
}
