using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Polly;
using Polly.Registry;
using RestSharp;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Bracket;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Web.Services.Bracket;
using DeckFlow.Web.Services.Scryfall;

namespace DeckFlow.Web.Services;

/// <summary>
/// A single confirmed or almost-confirmed combo from Commander Spellbook.
/// </summary>
public sealed record SpellbookCombo(
    IReadOnlyList<string> CardNames,
    IReadOnlyList<string> Results,
    string Instructions,
    int? Popularity = null,
    int? ManaValueNeeded = null)
{
    /// <summary>Structured inventory facts for agent observations.</summary>
    [JsonIgnore]
    public AgentComboPath? InventoryDetails { get; init; }

    internal IReadOnlyList<SpellbookTemplateRequirement> TemplateRequirements { get; init; } = [];
    /// <summary>Total quantity of unnamed template pieces the combo also needs (Spellbook <c>requires[]</c>).</summary>
    public int TemplateRequirementCount => TemplateRequirements.Sum(requirement => requirement.Quantity);
    internal bool HasTemplatePieces => TemplateRequirementCount > 0;
}

internal sealed record SpellbookTemplateRequirement(string? Name, int Quantity);

/// <summary>
/// A combo that is one card away from being complete in the submitted deck.
/// </summary>
public sealed record SpellbookAlmostCombo(
    string MissingCard,
    IReadOnlyList<string> CardsInDeck,
    IReadOnlyList<string> Results,
    string Instructions)
{
    /// <summary>Missing card color identity when supplied by the combo response.</summary>
    public IReadOnlyList<string>? MissingCardColorIdentity { get; init; }

    /// <summary>Color identity of the entire variant when supplied by Spellbook.</summary>
    public IReadOnlyList<string>? VariantColorIdentity { get; init; }

    /// <summary>Structured inventory facts for agent observations.</summary>
    [JsonIgnore]
    public AgentComboPath? InventoryDetails { get; init; }
}

/// <summary>
/// The combo lookup result for a deck.
/// </summary>
public sealed record CommanderSpellbookResult(
    IReadOnlyList<SpellbookCombo> IncludedCombos,
    IReadOnlyList<SpellbookAlmostCombo> AlmostIncludedCombos)
{
    /// <summary>Per-list cap metadata. Null by default when no counts are available.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SpellbookResultTruncation? Truncation { get; init; }

    /// <summary>Two-card combos selected from all included variants during parsing.</summary>
    internal IReadOnlyList<TwoCardCombo>? TwoCardCombos { get; init; }
}

/// <summary>
/// Looks up combos for a deck using the Commander Spellbook API.
/// </summary>
public interface ICommanderSpellbookService
{
    /// <summary>
    /// Returns combos that are fully in the deck and combos that are one card away,
    /// within the deck's color identity. Entries are sent under canonical Scryfall names when resolvable.
    /// Returns null if the API call fails.
    /// </summary>
    Task<CommanderSpellbookResult?> FindCombosAsync(
        IReadOnlyList<DeckEntry> entries,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Fetches and caches combo data from the Commander Spellbook backend API.
/// </summary>
public sealed class CommanderSpellbookService : ICommanderSpellbookService
{
    private const string ApiUrl = "https://backend.commanderspellbook.com/find-my-combos";
    private const int MaxIncluded = 20;
    private const int MaxAlmostIncluded = 15;
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(30);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ResiliencePipeline<RestResponse> _resiliencePipeline;
    private readonly IMemoryCache _memoryCache;
    private readonly ICanonicalCardNameResolver _canonicalCardNameResolver;
    private readonly ILogger<CommanderSpellbookService> _logger;
    private readonly Func<string, CancellationToken, Task<string?>> _postJsonAsync;
    private readonly bool _includeAgentDetail;

    internal CommanderSpellbookService(
        IHttpClientFactory httpClientFactory,
        ResiliencePipelineProvider<string> pipelineProvider,
        IMemoryCache memoryCache,
        ICanonicalCardNameResolver canonicalCardNameResolver,
        ILogger<CommanderSpellbookService>? logger = null,
        Func<string, CancellationToken, Task<string?>>? postJsonAsync = null,
        bool includeAgentDetail = false)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(pipelineProvider);
        ArgumentNullException.ThrowIfNull(memoryCache);
        ArgumentNullException.ThrowIfNull(canonicalCardNameResolver);
        _httpClientFactory = httpClientFactory;
        _resiliencePipeline = pipelineProvider.GetPipeline<RestResponse>("spellbook") ?? ResiliencePipeline<RestResponse>.Empty;
        _memoryCache = memoryCache;
        _canonicalCardNameResolver = canonicalCardNameResolver;
        _logger = logger ?? NullLogger<CommanderSpellbookService>.Instance;
        _postJsonAsync = postJsonAsync ?? PostJsonAsync;
        _includeAgentDetail = includeAgentDetail;
    }

    /// <inheritdoc/>
    public async Task<CommanderSpellbookResult?> FindCombosAsync(
        IReadOnlyList<DeckEntry> entries,
        CancellationToken cancellationToken = default)
    {
        var commanders = entries
            .Where(e => string.Equals(e.Board, "commander", StringComparison.OrdinalIgnoreCase))
            .Select(e => ToSpellbookName(e.Name))
            .ToList();

        var main = entries
            .Where(e => string.Equals(e.Board, "mainboard", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(e.Board, "commander", StringComparison.OrdinalIgnoreCase))
            .Select(e => ToSpellbookName(e.Name))
            .ToList();

        if (main.Count == 0)
        {
            return null;
        }

        IReadOnlyDictionary<string, string> sentNames;
        try
        {
            sentNames = await ResolveSentNamesAsync(main, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Why: Caller cancellation returns null, as it already does during the Spellbook POST.
            return null;
        }
        List<string> RemapNames(IEnumerable<string> names) => names
            .Select(n => sentNames.TryGetValue(n, out var sentName) && !string.IsNullOrWhiteSpace(sentName) ? sentName : n)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        commanders = RemapNames(commanders);
        main = RemapNames(main);

        // Why: Results depend on sent names, so aliases share cached results and resolved calls bypass fail-open entries.
        var cacheKey = $"spellbook:{_includeAgentDetail}:{string.Join("|", commanders)}::{string.Join("|", main)}";
        if (_memoryCache.TryGetValue<CommanderSpellbookResult>(cacheKey, out var cached) && cached is not null)
        {
            return cached;
        }

        var requestBody = BuildRequestJson(commanders, main);
        string? responseJson;
        try
        {
            responseJson = await _postJsonAsync(requestBody, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Commander Spellbook API call failed; continuing without combo data.");
            return null;
        }

        if (string.IsNullOrWhiteSpace(responseJson))
        {
            return null;
        }

        CommanderSpellbookResult? result;
        try
        {
            result = ParseResponse(responseJson, main, _includeAgentDetail);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to parse Commander Spellbook response; continuing without combo data.");
            return null;
        }

        if (result is not null)
        {
            _memoryCache.Set(cacheKey, result, CacheDuration);
        }

        return result;
    }

    private async Task<IReadOnlyDictionary<string, string>> ResolveSentNamesAsync(
        IReadOnlyList<string> main,
        CancellationToken cancellationToken)
    {
        var names = main.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var misses = new List<string>();
        foreach (var name in names)
        {
            // Why: Per-name entries let decks that differ by a few cards (Cut Lab decide) reuse earlier resolutions instead of calling Scryfall.
            if (_memoryCache.TryGetValue<string>(CanonicalNameCacheKey(name), out var canonical))
            {
                if (!string.IsNullOrEmpty(canonical))
                {
                    result[name] = canonical;
                }
            }
            else
            {
                misses.Add(name);
            }
        }

        if (misses.Count == 0)
        {
            return result;
        }

        try
        {
            var resolved = await _canonicalCardNameResolver.ResolveCanonicalNamesAsync(misses, cancellationToken).ConfigureAwait(false);
            foreach (var name in misses)
            {
                resolved.TryGetValue(name, out var canonical);
                _memoryCache.Set(CanonicalNameCacheKey(name), canonical ?? string.Empty, CacheDuration);
                if (!string.IsNullOrEmpty(canonical))
                {
                    result[name] = canonical;
                }
            }

            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Why: A Scryfall outage must not hide combos; null still means Spellbook is unavailable.
            _logger.LogWarning(ex, "Card-name canonicalization failed; sending {CardCount} Commander Spellbook names unresolved.", misses.Count);
            return result;
        }
    }

    internal static string BuildRequestJson(IReadOnlyList<string> commanders, IReadOnlyList<string> main)
    {
        var obj = new
        {
            commanders = commanders.Select(n => new { card = n, quantity = 1 }).ToList(),
            main = main.Where(n => !commanders.Contains(n, StringComparer.OrdinalIgnoreCase))
                       .Select(n => new { card = n, quantity = 1 })
                       .ToList()
        };
        return JsonSerializer.Serialize(obj);
    }

    private static string CanonicalNameCacheKey(string name) => "spellbook-canonical-name:" + name.ToUpperInvariant();

    private static string ToSpellbookName(string name)
    {
        // Why: Spellbook uses the same combined face-name form as Scryfall.
        return ScryfallCardResolver.NormalizeForScryfall(name.Trim());
    }

    /// <summary>Parses combos while preserving Spellbook's original card names.</summary>
    /// <param name="json">The Spellbook response JSON.</param>
    /// <param name="deckCardNames">Raw owned card names, normalized internally with <see cref="CardNormalizer.Normalize"/>.</param>
    /// <param name="includeAgentDetail">Whether to build inventory details and count variants beyond the display caps.</param>
    internal static CommanderSpellbookResult? ParseResponse(
        string json, IReadOnlyList<string> deckCardNames, bool includeAgentDetail = false)
    {
        var deckCardKeys = new HashSet<string>(deckCardNames.Select(CardNormalizer.Normalize), StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var results))
        {
            return null;
        }

        var twoCardCombos = new List<TwoCardCombo>();
        var (included, includedTotal) = ParseCappedVariants<SpellbookCombo>(
            results, "included", MaxIncluded, includeAgentDetail, scanPastCap: true,
            (variant, includeDisplayDetails) => ParseVariant(variant, includeDisplayDetails, includeAgentDetail, twoCardCombos));
        var (almostIncluded, almostTotal) = ParseCappedVariants<SpellbookAlmostCombo>(
            results, "almostIncluded", MaxAlmostIncluded, includeAgentDetail, scanPastCap: includeAgentDetail,
            (variant, includeDisplayDetails) => ParseAlmostVariant(variant, deckCardKeys, includeDisplayDetails, includeAgentDetail));

        return new CommanderSpellbookResult(included, almostIncluded)
        {
            Truncation = new SpellbookResultTruncation
            {
                IncludedTotal = includedTotal,
                IncludedReturned = included.Length,
                AlmostTotal = almostTotal,
                AlmostReturned = almostIncluded.Length,
            },
            TwoCardCombos = twoCardCombos,
        };
    }

    private static (T[] Returned, int? Total) ParseCappedVariants<T>(
        JsonElement results,
        string propertyName,
        int cap,
        bool includeAgentDetail,
        bool scanPastCap,
        Func<JsonElement, bool, (bool Eligible, T? Combo)> parse) where T : class
    {
        if (!results.TryGetProperty(propertyName, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return ([], null);
        }

        var returned = new List<T>(cap);
        var total = 0;
        foreach (var variant in array.EnumerateArray())
        {
            var includeDisplayDetails = returned.Count < cap;
            if (!includeDisplayDetails && !scanPastCap)
            {
                break;
            }

            try
            {
                var (eligible, combo) = parse(variant, includeDisplayDetails);
                if (includeAgentDetail && eligible)
                {
                    total++;
                }

                if (combo is not null)
                {
                    returned.Add(combo);
                }
            }
            catch (InvalidOperationException) when (!includeDisplayDetails)
            {
                // A malformed JSON value can prevent us from determining eligibility past the cap.
                if (includeAgentDetail)
                {
                    total++;
                }
            }
        }

        return (returned.ToArray(), includeAgentDetail ? total : null);
    }

    private static (bool Eligible, SpellbookCombo? Combo) ParseVariant(
        JsonElement variant, bool includeDisplayDetails, bool includeAgentDetail, List<TwoCardCombo> twoCardCombos)
    {
        var cards = ExtractCardNames(variant);
        if (!includeDisplayDetails && !includeAgentDetail && cards.Count != 2)
        {
            return (false, null);
        }

        var results = ExtractResults(variant);
        if (cards.Count == 0 || results.Count == 0)
        {
            return (false, null);
        }

        // Why: Bracket analysis needs every eligible two-card combo, even when display details are capped.
        if (!includeDisplayDetails)
        {
            if (cards.Count == 2
                && ExtractTemplateRequirements(variant, includeInventoryDetails: false).Requirements.Count == 0)
            {
                twoCardCombos.Add(new TwoCardCombo(cards, results));
            }

            return (true, null);
        }

        var instructions = ExtractInstructions(variant);
        // Top-level ranking scalars (popularity, manaValueNeeded). Use TryGetInt32
        // (NOT GetInt32) — GetInt32 throws on a decimal or out-of-Int32-range JSON
        // number even when ValueKind==Number. TryGetInt32 returns false → null, so a
        // malformed/absent value degrades to null and never fails the whole result.
        int? popularity = variant.TryGetProperty("popularity", out var pop)
            && pop.ValueKind == JsonValueKind.Number
            && pop.TryGetInt32(out var popVal)
            ? popVal
            : null;

        int? manaValueNeeded = variant.TryGetProperty("manaValueNeeded", out var mv)
            && mv.ValueKind == JsonValueKind.Number
            && mv.TryGetInt32(out var mvVal)
            ? mvVal
            : null;

        var (requirements, inventoryNames, hasDependencies) = ExtractTemplateRequirements(
            variant, includeInventoryDetails: includeAgentDetail);
        var combo = new SpellbookCombo(cards, results, instructions, popularity, manaValueNeeded)
        {
            InventoryDetails = includeAgentDetail ? ExtractInventoryDetails(variant, inventoryNames, hasDependencies) : null,
            TemplateRequirements = requirements,
        };
        if (SpellbookTwoCardCombos.CreateIfTwoCard(combo) is { } twoCardCombo)
        {
            twoCardCombos.Add(twoCardCombo);
        }

        return (true, combo);
    }

    private static (IReadOnlyList<SpellbookTemplateRequirement> Requirements, IReadOnlyList<string> InventoryNames,
        bool HasDependencies) ExtractTemplateRequirements(JsonElement variant, bool includeInventoryDetails)
    {
        if (!variant.TryGetProperty("requires", out var requires) || requires.ValueKind != JsonValueKind.Array)
        {
            return ([], [], false);
        }

        var requirements = new List<SpellbookTemplateRequirement>(requires.GetArrayLength());
        var inventoryNames = includeInventoryDetails ? new List<string>() : null;
        foreach (var requirement in requires.EnumerateArray())
        {
            var template = requirement.ValueKind == JsonValueKind.Object
                && requirement.TryGetProperty("template", out var value) ? value : default;

            // Why: Bracket counts positive quantities, while agent inventory records every dependency.
            var quantity = ReadQuantity(requirement);
            if (quantity > 0)
            {
                requirements.Add(new SpellbookTemplateRequirement(ReadTemplateName(template), quantity));
            }

            if (inventoryNames is not null && (ReadText(template, "name") ?? ReadId(template, "id")) is { } name)
            {
                inventoryNames.Add(name);
            }
        }

        return (requirements, inventoryNames is null ? [] : inventoryNames.ToArray(), requires.GetArrayLength() > 0);
    }

    private static int ReadQuantity(JsonElement requirement) =>
        requirement.ValueKind == JsonValueKind.Object
        && requirement.TryGetProperty("quantity", out var quantity)
        && quantity.ValueKind == JsonValueKind.Number
        && quantity.TryGetInt32(out var value)
            ? value
            : 1;

    private static string? ReadTemplateName(JsonElement template) =>
        template.ValueKind == JsonValueKind.Object
        && template.TryGetProperty("name", out var name)
        && name.ValueKind == JsonValueKind.String
            ? name.GetString()
            : null;

    private static IReadOnlyList<string>? ExtractMissingCardIdentity(JsonElement variant, string missingCard)
    {
        if (!variant.TryGetProperty("uses", out var uses) || uses.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var use in uses.EnumerateArray())
        {
            if (use.TryGetProperty("card", out var card)
                && card.TryGetProperty("name", out var name)
                && string.Equals(name.GetString(), missingCard, StringComparison.OrdinalIgnoreCase)
                && card.TryGetProperty("identity", out var identity)
                && identity.ValueKind == JsonValueKind.String)
            {
                return ParseColorIdentity(identity.GetString());
            }
        }
        return null;
    }

    private static IReadOnlyList<string>? ParseColorIdentity(string? value)
    {
        if (value == "C")
        {
            return [];
        }
        return !string.IsNullOrEmpty(value) && value.All(color => "WUBRG".Contains(color))
            ? value.Select(color => color.ToString()).ToArray()
            : null;
    }

    private static (bool Eligible, SpellbookAlmostCombo? Combo) ParseAlmostVariant(
        JsonElement variant, HashSet<string> deckCardNames, bool includeDisplayDetails, bool includeAgentDetail)
    {
        var allCards = ExtractCardNames(variant);
        var results = ExtractResults(variant);
        if (allCards.Count == 0 || results.Count == 0)
        {
            return (false, null);
        }

        var missing = new List<string>();
        var inDeck = new List<string>();
        foreach (var card in allCards)
        {
            var destination = deckCardNames.Contains(CardNormalizer.Normalize(card)) ? inDeck : missing;
            destination.Add(card);
        }

        // Only include if exactly one card is missing (one card away)
        if (missing.Count != 1)
        {
            return (false, null);
        }

        if (!includeDisplayDetails)
        {
            return (true, null);
        }

        AgentComboPath? inventoryDetails = null;
        if (includeAgentDetail)
        {
            var (_, inventoryNames, hasDependencies) = ExtractTemplateRequirements(variant, includeInventoryDetails: true);
            inventoryDetails = ExtractInventoryDetails(variant, inventoryNames, hasDependencies);
        }

        return (true, new SpellbookAlmostCombo(missing[0], inDeck, results, ExtractInstructions(variant))
        {
            InventoryDetails = inventoryDetails,
            MissingCardColorIdentity = ExtractMissingCardIdentity(variant, missing[0]),
            VariantColorIdentity = variant.TryGetProperty("identity", out var identity)
                && identity.ValueKind == JsonValueKind.String
                ? ParseColorIdentity(identity.GetString())
                : null,
        });
    }

    // Commander Spellbook variant shape notes for the deferred candidate-matching phase:
    // - `requires[]` is the template-slot list (for example `template.name`, `template.scryfallQuery`,
    //   and `template.scryfallApi` describe the "View N Cards" enumeration source for that slot).
    // - `of[].id` is the parent/grouping key for "variants of this combo".
    // - `includes[].id` records sub-combo composition and is distinct from `of`.
    // - `variantCount` is the sibling variant count for the same grouped combo.
    // - `popularity` is already parsed below and is the EDHREC deck-count source.
    // TODO(follow-on phase): requires/of/includes shape — see 110.1-RESEARCH.md §1b
    private static IReadOnlyList<string> ExtractCardNames(JsonElement variant)
    {
        if (!variant.TryGetProperty("uses", out var uses) || uses.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return uses.EnumerateArray()
            .Select(use => use.TryGetProperty("card", out var card)
                && card.TryGetProperty("name", out var name)
                ? name.GetString() ?? string.Empty
                : string.Empty)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToList();
    }

    private static IReadOnlyList<string> ExtractResults(JsonElement variant)
    {
        if (!variant.TryGetProperty("produces", out var produces) || produces.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return produces.EnumerateArray()
            .Select(p => p.TryGetProperty("feature", out var feature)
                && feature.TryGetProperty("name", out var name)
                ? name.GetString() ?? string.Empty
                : string.Empty)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static AgentComboPath ExtractInventoryDetails(
        JsonElement variant, IReadOnlyList<string> requiredTemplates, bool hasTemplateDependencies) =>
        new()
        {
            Id = ReadId(variant, "id") ?? string.Empty,
            Groups = ReadComboLinks(variant, "of"),
            Dependencies = ReadComboLinks(variant, "includes"),
            Pieces = ReadArray(variant, "uses").Where(use =>
                    use.ValueKind == JsonValueKind.Object && use.TryGetProperty("card", out var card)
                    && ReadText(card, "name") is not null)
                .Select(ReadInventoryPiece).ToArray(),
            UntrustedPrerequisites = new[]
                {
                    ReadText(variant, "easyPrerequisites"),
                    ReadText(variant, "notablePrerequisites"),
                }
                .OfType<string>().Select(AgentUntrustedText.FromProvider).ToArray(),
            ManaNeeded = ReadText(variant, "manaNeeded"),
            ManaValueNeeded = ReadCount(variant, "manaValueNeeded"),
            RequiredTemplates = requiredTemplates,
            HasTemplateDependencies = hasTemplateDependencies,
        };

    private static AgentComboPiece ReadInventoryPiece(JsonElement use)
    {
        var card = use.GetProperty("card");
        var quantity = ReadCount(use, "quantity");
        var cardStates = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var zone in new[] { "battlefield", "exile", "library", "graveyard" })
        {
            if (ReadText(use, $"{zone}CardState") is { } state)
            {
                cardStates.Add(zone, state);
            }
        }

        return new AgentComboPiece
        {
            Name = card.GetProperty("name").GetString(),
            SourceCardId = ReadId(card, "id"),
            OracleId = Guid.TryParse(ReadText(card, "oracleId"), out var oracleId) ? oracleId : null,
            Quantity = quantity is > 0 ? quantity : null,
            ExecutionZones = use.TryGetProperty("zoneLocations", out var locations)
                && locations.ValueKind == JsonValueKind.Array
                ? ReadArray(use, "zoneLocations").Where(zone => zone.ValueKind == JsonValueKind.String)
                    .Select(zone => zone.GetString()!).ToArray()
                : null,
            CardStates = cardStates.Count > 0 ? cardStates : null,
            MustBeCommander = use.TryGetProperty("mustBeCommander", out var commander)
                && commander.ValueKind is JsonValueKind.True or JsonValueKind.False ? commander.GetBoolean() : null,
        };
    }

    private static IReadOnlyList<string> ReadComboLinks(JsonElement variant, string property) =>
        ReadArray(variant, property).Select(link => ReadId(link, "id")).OfType<string>().ToArray();

    private static IEnumerable<JsonElement> ReadArray(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().ToArray()
            : [];

    private static string? ReadId(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.Number
            ? value.GetRawText()
            : ReadText(element, property);

    private static int? ReadCount(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out var count) ? count : null;

    private static string? ReadText(JsonElement element, string property)
    {
        var text = element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return text.Length > 300 ? text[..300].TrimEnd() + "…" : text;
    }

    private static string ExtractInstructions(JsonElement variant)
    {
        if (variant.TryGetProperty("description", out var desc))
        {
            var text = desc.GetString() ?? string.Empty;
            // Trim to first 300 chars to keep prompt size manageable
            return text.Length > 300 ? text[..300].TrimEnd() + "…" : text;
        }

        return string.Empty;
    }

    private async Task<string?> PostJsonAsync(string requestBody, CancellationToken cancellationToken)
    {
        var httpClient = _httpClientFactory.CreateClient("commander-spellbook");
        var restClient = new RestClient(httpClient);
        var request = new RestRequest(ApiUrl, Method.Post);
        request.AddStringBody(requestBody, ContentType.Json);

        var response = await _resiliencePipeline.ExecuteAsync(
            async ct => await restClient.ExecuteAsync(request, ct).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessful)
        {
            throw new HttpRequestException(
                $"Spellbook POST failed: HTTP {(int)response.StatusCode}",
                inner: null,
                statusCode: response.StatusCode);
        }

        return response.Content;
    }
}
