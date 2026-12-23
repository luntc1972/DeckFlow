using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Modular;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentRunCardCatalogTests
{
    private static readonly Guid FirstCard = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid SecondCard = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly JsonSerializerOptions Stored = new(JsonSerializerDefaults.Web);

    [Fact]
    public void SerializeCatalog_UsesLegacyPropertyNames()
    {
        var blob = CreateBlob((FirstCard, "Fixture Commander"));

        Assert.Equal(new[] { "cards", "kind" }, PropertyNames(blob));
        Assert.Equal(new[] { "commanderFacts", "legality", "name" },
            PropertyNames(blob.GetProperty("cards").GetProperty(FirstCard.ToString("D"))));

        static string[] PropertyNames(JsonElement element) =>
            element.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ToArray();
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"kind":2}""")]
    [InlineData("""{"kind":"other","cards":{}}""")]
    public void TryRead_WithoutMatchingKind_ReturnsNull(string json)
    {
        using var document = JsonDocument.Parse(json);

        Assert.Null(AgentRunCardCatalog.TryRead(document.RootElement));
    }

    [Fact]
    public void TryRead_WithMatchingKind_ReturnsCatalog()
    {
        using var document = JsonDocument.Parse("""
            {"kind":"deckflow.agent.card-catalog.v2","cards":{"00000000-0000-0000-0000-000000000001":{"name":"Fixture Commander","commanderFacts":null,"legality":null}}}
            """);

        var catalog = Assert.IsType<AgentRunCardCatalog>(AgentRunCardCatalog.TryRead(document.RootElement));

        Assert.Equal(AgentRunCardCatalog.BlobKind, catalog.Kind);
        Assert.Equal("Fixture Commander", catalog.Cards[FirstCard].Name);
    }

    [Fact]
    public void Merge_FirstInitialAndOrderedExtensions_KeepFirstCardForEachId()
    {
        var state = CreateState() with
        {
            BlobHashes = ["extension-2", "non-catalog", "initial", "other-initial", "extension-1"],
            CatalogExtensionHashes = ["extension-1", "extension-2"]
        };
        var blobs = new Dictionary<string, JsonElement>
        {
            ["non-catalog"] = JsonSerializer.SerializeToElement(0),
            ["initial"] = CreateBlob((FirstCard, "Initial")),
            ["other-initial"] = CreateBlob((SecondCard, "Other initial")),
            ["extension-1"] = CreateBlob((FirstCard, "Replacement"), (SecondCard, "First extension")),
            ["extension-2"] = CreateBlob((SecondCard, "Second extension"))
        };

        var cards = AgentRunCardCatalog.Merge(state, hash => blobs[hash]);

        Assert.NotNull(cards);
        Assert.Equal(2, cards.Count);
        Assert.Equal("Initial", cards[FirstCard].Name);
        Assert.Equal("First extension", cards[SecondCard].Name);
    }

    [Fact]
    public void Merge_NoInitialCatalogWithValidExtension_ReturnsExtensionCards()
    {
        var state = CreateState() with
        {
            BlobHashes = ["extension"],
            CatalogExtensionHashes = ["extension"]
        };

        var cards = AgentRunCardCatalog.Merge(state, _ => CreateBlob((FirstCard, "Extension")));

        Assert.NotNull(cards);
        Assert.Equal("Extension", Assert.Single(cards).Value.Name);
    }

    [Fact]
    public void Merge_NoInitialCatalogAndNoExtension_ReturnsEmpty()
    {
        var cards = AgentRunCardCatalog.Merge(CreateState(), hash => throw new InvalidOperationException(hash));

        Assert.NotNull(cards);
        Assert.Empty(cards);
    }

    [Fact]
    public void Merge_EmptyInitialAndExtensionCatalogs_ReturnsEmpty()
    {
        var state = CreateState() with
        {
            BlobHashes = ["initial", "extension"],
            CatalogExtensionHashes = ["extension"]
        };

        var cards = AgentRunCardCatalog.Merge(state, _ => CreateBlob());

        Assert.NotNull(cards);
        Assert.Empty(cards);
    }

    [Fact]
    public void Merge_ExtensionWithWrongKind_ReturnsNull()
    {
        var state = CreateState() with
        {
            BlobHashes = ["initial", "extension"],
            CatalogExtensionHashes = ["extension"]
        };

        var cards = AgentRunCardCatalog.Merge(state,
            hash => hash == "initial" ? CreateBlob() : JsonSerializer.SerializeToElement(0));

        Assert.Null(cards);
    }

    [Fact]
    public void Merge_SearchForInitialCatalog_SkipsKnownNonCatalogBlobs()
    {
        var state = CreateState() with
        {
            BlobHashes = ["revision", "preview", "observation", "decision", "initial"],
            RevisionHashes = new Dictionary<Guid, string> { [Guid.Empty] = "revision" },
            RevisionPreviews = new Dictionary<string, string> { ["key"] = "preview" },
            ObservationCache = new Dictionary<string, string> { ["key"] = "observation" },
            Decisions =
            [
                new AgentRunDecision
                {
                    Operation = AgentOperation.Observe,
                    RevisionId = Guid.Empty,
                    CurrentRevisionId = Guid.Empty,
                    RecordedAt = DateTimeOffset.UnixEpoch,
                    EvidenceHashes = ["decision"]
                }
            ]
        };
        var requested = new List<string>();

        var cards = AgentRunCardCatalog.Merge(state, hash =>
        {
            requested.Add(hash);
            return CreateBlob((FirstCard, "Initial"));
        });

        Assert.Equal("initial", Assert.Single(requested));
        Assert.NotNull(cards);
        Assert.Equal("Initial", Assert.Single(cards).Value.Name);
    }

    /// <summary>Reads catalogs written before the optional display fields existed.</summary>
    [Fact]
    public void CardDetails_LegacyV2Blob_ReadsWithNullDetails()
    {
        using var document = JsonDocument.Parse("""
            {"kind":"deckflow.agent.card-catalog.v2","cards":{"00000000-0000-0000-0000-000000000001":{"name":"Fixture Commander","commanderFacts":null,"legality":null}}}
            """);

        var catalog = Assert.IsType<AgentRunCardCatalog>(AgentRunCardCatalog.TryRead(document.RootElement));
        var card = catalog.Cards[FirstCard];
        Assert.Equal("Fixture Commander", card.Name);
        Assert.Null(catalog.CardDetails);
        Assert.Null(card.TypeLine);
        Assert.Null(card.ManaCost);
        Assert.Null(card.Categories);
        Assert.Null(card.Roles);
    }

    /// <summary>Accepts a v2 catalog containing a property from a future writer.</summary>
    [Fact]
    public void CardDetails_V2BlobWithUnknownProperty_ReadsKnownFields()
    {
        using var document = JsonDocument.Parse("""
            {"kind":"deckflow.agent.card-catalog.v2","futureProperty":true,"cards":{"00000000-0000-0000-0000-000000000001":{"name":"Fixture Land","typeLine":"Basic Land","manaCost":""}}}
            """);

        var catalog = Assert.IsType<AgentRunCardCatalog>(AgentRunCardCatalog.TryRead(document.RootElement));
        var card = catalog.Cards[FirstCard];
        Assert.Equal("Fixture Land", card.Name);
        Assert.Equal("Basic Land", card.TypeLine);
        Assert.Equal("", card.ManaCost);
    }

    /// <summary>Reads initial and extension payloads using the v2 records from before card details.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CardDetails_NewV2Blob_LegacyRecordsReadNamesAndLegality(bool initial)
    {
        var card = new AgentRunCatalogCard
        {
            Name = initial ? "Fixture Commander" : "Fixture Artifact",
            CommanderFacts = initial
                ? new AgentCommanderFacts { TypeLine = "Legendary Creature", OracleText = "Fixture text", Keywords = ["Flying"], FaceTexts = ["Fixture face"] }
                : null,
            Legality = new ModularCardLegalityFacts { ColorIdentity = ["U"], IsBanned = false, IsSingletonExempt = false },
            TypeLine = initial ? "Legendary Creature" : "Artifact",
            ManaCost = initial ? "{2}{U}" : "{1}",
            Categories = initial ? ["Owner category"] : null
        };
        var catalog = new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind,
            new Dictionary<Guid, AgentRunCatalogCard> { [FirstCard] = card })
        {
            CardDetails = initial ? new AgentRunCardDetails() : null
        };
        var blob = JsonSerializer.SerializeToElement(catalog, Stored);

        var legacy = Assert.IsType<LegacyCatalog>(blob.Deserialize<LegacyCatalog>(Stored));
        Assert.Equal("deckflow.agent.card-catalog.v2", legacy.Kind);
        var entry = Assert.Single(legacy.Cards);
        Assert.Equal(FirstCard, entry.Key);
        Assert.Equal(card.Name, entry.Value.Name);
        Assert.Equivalent(card.CommanderFacts, entry.Value.CommanderFacts, strict: true);
        Assert.Equivalent(card.Legality, entry.Value.Legality, strict: true);
    }

    /// <summary>Keeps the initial card details when an extension repeats its ID.</summary>
    [Fact]
    public void CardDetails_MergeWithDuplicateExtensionCard_KeepsInitialDetails()
    {
        var state = CreateState() with
        {
            BlobHashes = ["initial", "extension"],
            CatalogExtensionHashes = ["extension"]
        };
        var initialCard = new AgentRunCatalogCard
        {
            Name = "Initial",
            TypeLine = "Basic Land",
            ManaCost = "",
            Categories = ["Owner category"]
        };
        var initial = JsonSerializer.SerializeToElement(new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind,
            new Dictionary<Guid, AgentRunCatalogCard> { [FirstCard] = initialCard })
        {
            CardDetails = new AgentRunCardDetails()
        }, Stored);

        var cards = AgentRunCardCatalog.Merge(state, hash => hash == "initial" ? initial : CreateBlob((FirstCard, "Extension")));

        Assert.NotNull(cards);
        var card = Assert.Single(cards).Value;
        Assert.Equal("Initial", card.Name);
        Assert.Equal("Basic Land", card.TypeLine);
        Assert.Equal("", card.ManaCost);
        Assert.Equal(new[] { "Owner category" }, card.Categories);
    }

    /// <summary>Keeps later extension cards after a catalog extension throws.</summary>
    [Theory]
    [InlineData("{", "JsonReaderException")]
    [InlineData("""{"kind":"deckflow.agent.card-catalog.v2","cards":{"00000000-0000-0000-0000-000000000002":{"name":null}}}""", "JsonException")]
    public void ReadForRevision_ThrowingExtensionPrecedesValidExtension_KeepsLaterCardsAndReportsError(
        string damagedJson, string expectedDetail)
    {
        var state = CreateState() with
        {
            BlobHashes = ["initial", "damaged", "later"],
            CatalogExtensionHashes = ["damaged", "later"]
        };
        var blobs = new Dictionary<string, JsonElement>
        {
            ["initial"] = CreateBlob((FirstCard, "Initial")),
            ["later"] = CreateBlob((SecondCard, "Later"))
        };

        var (cards, _, _, detail) = AgentRunCardCatalog.ReadForRevision(state, hash =>
        {
            if (hash != "damaged")
            {
                return blobs[hash];
            }

            using var document = JsonDocument.Parse(damagedJson);
            return document.RootElement.Clone();
        });

        Assert.Equal(expectedDetail, detail);
        Assert.Equal("Initial", cards[FirstCard].Name);
        Assert.Equal("Later", cards[SecondCard].Name);
    }

    /// <summary>Discards wrong-typed type lines while reading the surrounding fields and cards.</summary>
    [Theory]
    [InlineData("42")]
    [InlineData("""{"text":"Creature"}""")]
    [InlineData("""["Creature"]""")]
    public void TryRead_WrongTypedTypeLine_KeepsOtherFieldsAndCards(string typeLine)
    {
        using var document = JsonDocument.Parse($$$"""
            {"kind":"{{{AgentRunCardCatalog.BlobKind}}}","cards":{
                "{{{FirstCard}}}":{"name":"First","typeLine":{{{typeLine}}},"manaCost":"{G}","roles":["Ramp"],"categories":["Land"]},
                "{{{SecondCard}}}":{"name":"Second","typeLine":"Artifact"}
            }}
            """);

        var catalog = AgentRunCardCatalog.TryRead(document.RootElement);

        Assert.NotNull(catalog);
        Assert.Equal(2, catalog.Cards.Count);
        var first = catalog.Cards[FirstCard];
        Assert.Equal("First", first.Name);
        Assert.Null(first.TypeLine);
        Assert.Equal("{G}", first.ManaCost);
        Assert.Equal(new[] { "Ramp" }, first.Roles);
        Assert.Equal(new[] { "Land" }, first.Categories);
        var second = catalog.Cards[SecondCard];
        Assert.Equal("Second", second.Name);
        Assert.Equal("Artifact", second.TypeLine);
    }

    private sealed record LegacyCatalog(string Kind, IReadOnlyDictionary<Guid, LegacyCard> Cards);

    private sealed record LegacyCard
    {
        public required string Name { get; init; }
        public AgentCommanderFacts? CommanderFacts { get; init; }
        public ModularCardLegalityFacts? Legality { get; init; }
    }

    private static JsonElement CreateBlob(params (Guid Id, string Name)[] cards) =>
        JsonSerializer.SerializeToElement(new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind,
            cards.ToDictionary(card => card.Id, card => new AgentRunCatalogCard { Name = card.Name })), Stored);

    private static AgentRunState CreateState() => new()
    {
        RunId = Guid.Empty,
        RunSpec = new AgentRunSpec { RunId = Guid.Empty },
        CurrentRevisionId = Guid.Empty
    };
}
