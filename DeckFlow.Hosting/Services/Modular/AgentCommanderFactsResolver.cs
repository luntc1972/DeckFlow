using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Modular;
using DeckFlow.Web.Services.Scryfall;
using RestSharp;

namespace DeckFlow.Web.Services.Modular;

/// <summary>Resolves canonical card facts through the shared Scryfall services.</summary>
public sealed class AgentCommanderFactsResolver(
    IScryfallCardResolver scryfallCardResolver,
    IScryfallRulingsSource? rulingsSource = null) : IAgentCommanderFacts, IAgentCardFacts
{
    private IReadOnlyDictionary<Guid, AgentCommanderFacts> _facts = new Dictionary<Guid, AgentCommanderFacts>();

    /// <summary>Replaces the loaded snapshot with facts for the requested canonical IDs.</summary>
    public async Task LoadAsync(IReadOnlyCollection<Guid> cardIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cardIds);
        _facts = new Dictionary<Guid, AgentCommanderFacts>();
        var facts = new Dictionary<Guid, AgentCommanderFacts>();
        var ids = cardIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        foreach (var batch in ScryfallBatching.Chunk(ids, ScryfallLimits.CollectionBatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var response = await ExecuteCollectionAsync(batch, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if ((int)response.StatusCode is < 200 or >= 300 || response.Data?.Data is null)
            {
                continue;
            }

            var requested = batch.ToHashSet();
            foreach (var card in response.Data.Data)
            {
                if (Guid.TryParse(card.Id, out var cardId) && requested.Contains(cardId))
                {
                    facts[cardId] = MapFacts(card);
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        _facts = facts;
    }

    /// <inheritdoc />
    public AgentCommanderFacts? GetFacts(Guid cardId) => _facts.GetValueOrDefault(cardId);

    // Why: Bound Oracle and rulings in model-visible evidence while preserving the original wording.
    private const int MaxFactTextLength = 4096;

    // Why: A card with many rulings must still fit in the observation's bounded result.
    private const int MaxRulingsPerCard = 20;

    private static readonly string[] AlternateCostKeywords =
    [
        "Awaken", "Bestow", "Blitz", "Cleave", "Dash", "Disguise", "Disturb", "Emerge", "Escape",
        "Evoke", "Flashback", "Foretell", "Impending", "Jump-start", "Madness", "Miracle", "Morph",
        "Mutate", "Overload", "Plot", "Prototype", "Prowl", "Spectacle", "Surge", "Suspend", "Undaunted"
    ];

    /// <inheritdoc />
    public async Task<IReadOnlyList<AgentCardFacts>?> ResolveAsync(
        IReadOnlyList<Guid> canonicalIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(canonicalIds);
        if (canonicalIds.Count > AgentCostTable.MaxScryfallCollectionIds)
        {
            throw new ArgumentOutOfRangeException(nameof(canonicalIds));
        }

        var requested = canonicalIds.Where(id => id != Guid.Empty).ToHashSet();
        if (requested.Count == 0)
        {
            return [];
        }

        var response = await ExecuteCollectionAsync(requested, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if ((int)response.StatusCode is < 200 or >= 300 || response.Data?.Data is not { } cards)
        {
            return null;
        }

        // The shared transport DTO omits colors. Read only those fields from the same payload.
        using var document = ReadCollectionContent(response.Content);
        var rawCards = IndexRawCards(document, requested);
        var facts = new List<AgentCardFacts>();
        foreach (var card in cards)
        {
            if (Guid.TryParse(card.Id, out var id) && requested.Remove(id))
            {
                facts.Add(MapCardFacts(card, id, rawCards.GetValueOrDefault(id)));
            }
        }

        return facts.ToArray();
    }

    /// <inheritdoc />
    public async Task<AgentCardRulings?> GetRulingsAsync(Guid canonicalId, CancellationToken cancellationToken = default)
    {
        if (rulingsSource is null || canonicalId == Guid.Empty)
        {
            return null;
        }

        var result = await rulingsSource.GetRulingsAsync(canonicalId.ToString("D"), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!result.IsAvailable)
        {
            return null;
        }

        var truncated = result.Rulings.Count > MaxRulingsPerCard;
        var items = new List<AgentCardRuling>();
        foreach (var ruling in result.Rulings.Take(MaxRulingsPerCard))
        {
            items.Add(new AgentCardRuling
            {
                PublishedAt = ruling.PublishedAt,
                Source = ruling.Source,
                Comment = LimitText(ruling.Comment, ref truncated),
            });
        }

        return new AgentCardRulings { Items = items.ToArray(), Truncated = truncated };
    }

    private Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(
        IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var request = new RestRequest("cards/collection", Method.Post);
        request.AddJsonBody(new { identifiers = ids.Select(id => new { id }).ToArray() });
        return scryfallCardResolver.ExecuteCollectionAsync(request, cancellationToken);
    }

    private static AgentCardFacts MapCardFacts(ScryfallCard card, Guid id, JsonElement raw)
    {
        var truncated = false;
        var oracle = LimitText(card.OracleText, ref truncated);
        IReadOnlyList<AgentCardFaceFacts>? faces = RequiresFaces(card) ? null : [];
        if (card.CardFaces is { Count: > 0 } sourceFaces)
        {
            var rawFaces = Property(raw, "card_faces");
            var mapped = new List<AgentCardFaceFacts>(sourceFaces.Count);
            for (var index = 0; index < sourceFaces.Count; index++)
            {
                var face = sourceFaces[index];
                var faceOracle = LimitText(face.OracleText, ref truncated);
                var rawFace = rawFaces.ValueKind == JsonValueKind.Array && index < rawFaces.GetArrayLength()
                    ? rawFaces[index]
                    : default;
                mapped.Add(new AgentCardFaceFacts
                {
                    Name = face.Name,
                    ManaCost = face.ManaCost,
                    TypeLine = face.TypeLine,
                    OracleText = faceOracle,
                    Colors = ReadColors(rawFace),
                    AlternateCostEvidence = ReadAlternateCostEvidence(faceOracle),
                });
            }

            faces = mapped.ToArray();
        }

        return new AgentCardFacts
        {
            CardId = id,
            Name = card.Name,
            OracleId = card.OracleId,
            ManaCost = card.ManaCost,
            Layout = card.Layout,
            ProducedMana = card.ProducedMana?.ToArray(),
            TypeLine = card.TypeLine,
            OracleText = oracle,
            Keywords = card.Keywords?.ToArray(),
            Colors = ReadColors(raw),
            ColorIdentity = card.ColorIdentity?.ToArray(),
            Legalities = ReadLegalities(card),
            Faces = faces,
            AlternateCostEvidence = ReadAlternateCostEvidence(oracle),
            Truncated = truncated,
        };
    }

    private static IReadOnlyDictionary<string, string>? ReadLegalities(ScryfallCard card)
    {
        const string commander = "commander";
        var legalities = card.Legalities?.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
        // Why: Use the validator's status mapping without making the result depend on color identity or copy limits.
        var validatorFacts = ModularCardLegalityRules.CreateFacts(card.Name, typeLine: null, oracleTexts: [],
            colorIdentity: [], legalities: legalities);
        string? status = validatorFacts?.IsBanned switch
        {
            true => CommanderLegalityStatus.Banned,
            false => CommanderLegalityStatus.Legal,
            null => legalities.GetValueOrDefault(commander),
        };

        if (status is not null)
        {
            legalities[commander] = status;
        }

        return legalities.Count > 0 ? new SortedDictionary<string, string>(legalities, StringComparer.Ordinal) : null;
    }

    private static string? LimitText(string? text, ref bool truncated)
    {
        if (text is null || text.Length <= MaxFactTextLength)
        {
            return text;
        }

        truncated = true;
        var length = char.IsHighSurrogate(text[MaxFactTextLength - 1]) ? MaxFactTextLength - 1 : MaxFactTextLength;
        return text[..length];
    }

    private static IReadOnlyList<string> ReadAlternateCostEvidence(string? oracle) =>
        oracle?.Split('\n').Where(line =>
            line.Contains("rather than pay", StringComparison.OrdinalIgnoreCase)
            || line.Contains("without paying", StringComparison.OrdinalIgnoreCase)
            || line.Contains("alternative cost", StringComparison.OrdinalIgnoreCase)
            || AlternateCostKeywords.Any(keyword => line.StartsWith(keyword + " ", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith(keyword + "—", StringComparison.OrdinalIgnoreCase))).ToArray() ?? [];

    private static JsonDocument? ReadCollectionContent(string? content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return null;
        }

        try
        {
            return JsonDocument.Parse(content);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IReadOnlyDictionary<Guid, JsonElement> IndexRawCards(
        JsonDocument? document, IReadOnlySet<Guid> requested)
    {
        var index = new Dictionary<Guid, JsonElement>();
        var data = Property(document?.RootElement ?? default, "data");
        if (data.ValueKind == JsonValueKind.Array)
        {
            foreach (var card in data.EnumerateArray())
            {
                var id = Property(card, "id");
                if (id.ValueKind == JsonValueKind.String && id.TryGetGuid(out var canonicalId) && requested.Contains(canonicalId))
                {
                    index.TryAdd(canonicalId, card);
                }
            }
        }

        return index;
    }

    private static JsonElement Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    private static IReadOnlyList<string>? ReadColors(JsonElement card)
    {
        var colors = Property(card, "colors");
        return colors.ValueKind == JsonValueKind.Array && colors.EnumerateArray().All(color => color.ValueKind == JsonValueKind.String)
            ? colors.EnumerateArray().Select(color => color.GetString()!).ToArray()
            : null;
    }

    private static bool RequiresFaces(ScryfallCard card) =>
        card.TypeLine?.Contains(" // ", StringComparison.Ordinal) == true
        || card.Name?.Contains(" // ", StringComparison.Ordinal) == true
        || card.Layout is "split" or "flip" or "transform" or "modal_dfc" or "adventure"
            or "double_faced_token" or "reversible_card" or "art_series";

    private static AgentCommanderFacts MapFacts(ScryfallCard card)
    {
        string? typeLine = card.TypeLine;
        var oracleText = card.OracleText;
        IReadOnlyList<string?>? faceTexts;
        if (card.CardFaces is { Count: > 0 } faces)
        {
            // Preserve ordered face types in the existing combined type-line contract.
            typeLine = typeLine is not null && faces.All(face => !string.IsNullOrWhiteSpace(face.TypeLine))
                ? string.Join(" // ", faces.Select(face => face.TypeLine))
                : null;
            faceTexts = faces.Select(face => face.OracleText).ToArray();
            if (oracleText is null && faces.Count >= 2 && faceTexts.All(text => text is not null))
            {
                // Multi-faced cards may have all Oracle text on their faces, not the card object.
                oracleText = string.Empty;
            }

            if (faces.Count < 2)
            {
                faceTexts = null;
            }
        }
        else
        {
            // A missing face collection on a multi-faced card is not evidence of no faces.
            faceTexts = RequiresFaces(card) ? null : [];
        }

        return new AgentCommanderFacts
        {
            TypeLine = typeLine,
            OracleText = oracleText,
            Keywords = card.Keywords?.ToArray(),
            FaceTexts = faceTexts
        };
    }
}
