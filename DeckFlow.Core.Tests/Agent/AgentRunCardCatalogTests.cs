using System.Text.Json;
using DeckFlow.Core.Agent;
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
