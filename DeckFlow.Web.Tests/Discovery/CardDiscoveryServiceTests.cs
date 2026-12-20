using System.Net;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Models;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Discovery;
using DeckFlow.Web.Services.Scryfall;
using RestSharp;
using Xunit;

namespace DeckFlow.Web.Tests.Discovery;

public sealed class CardDiscoveryServiceTests
{
    private static CardDiscoveryRequest Request => new() { CommanderNames = ["Leader"], RoleKey = "draw" };

    [Fact]
    public async Task DiscoverAsync_ReportsProviderQuery()
    {
        var fixture = new Fixture();
        fixture.Provider.ExecutedQuery = "provider executed query";
        var result = await fixture.Service.DiscoverAsync(Request);
        Assert.Equal(fixture.Provider.ExecutedQuery, result.ScryfallQuery);
    }

    [Fact]
    public async Task DiscoverAsync_PartnerCommanders_QueriesUnionIdentity()
    {
        var fixture = new Fixture();
        fixture.Resolver.Cards = [Card("Leader", ["R", "U"]), Card("Partner", ["W", "R"])];
        var result = await fixture.Service.DiscoverAsync(Request with { CommanderNames = ["Leader", "Partner"] });
        Assert.Equal(new[] { "W", "U", "R" }, result.ColorIdentity);
        Assert.Equal(result.ColorIdentity, fixture.Provider.Query!.ColorIdentity);
        Assert.Equal(
            """(legal:commander or !"Griselbrand" or !"Sylvan Primordial") -is:extra game:paper id<=wur (-t:land or is:mdfc or is:transform) otag:draw""",
            result.ScryfallQuery);
        Assert.Equal(1, fixture.Resolver.Calls);
    }

    [Fact]
    public async Task DiscoverAsync_GriselbrandWithUpstreamBan_ReturnsResolvedLegalCandidate()
    {
        var griselbrand = Card("Griselbrand", ["B"]) with
        {
            ManaCost = "{4}{B}{B}{B}{B}",
            TypeLine = "Legendary Creature — Demon",
            OracleText = "Flying, lifelink\nPay 7 life: Draw seven cards.",
            Cmc = 8,
            Legalities = new Dictionary<string, string> { ["commander"] = "banned" },
        };
        var scryfallCards = new[] { griselbrand, griselbrand with { Name = "Other Upstream Ban" } };
        using var client = new HttpClient { BaseAddress = new Uri("https://api.scryfall.com/") };
        var provider = new ScryfallCardDiscoveryProvider(
            new FakeScryfallRestClientFactory(client),
            new FakeResiliencePipelineProvider(),
            new EmbeddedCommanderRulesetProvider(),
            executeAsyncOverride: (request, _) =>
            {
                var query = Assert.IsType<string>(Assert.Single(request.Parameters, parameter => parameter.Name == "q").Value);
                var hits = scryfallCards.Where(card =>
                    !query.Contains("legal:commander", StringComparison.Ordinal)
                    || card.Legalities!["commander"] == "legal"
                    || query.Contains($"!\"{card.Name}\"", StringComparison.Ordinal)).ToList();

                return Task.FromResult(new RestResponse<ScryfallSearchResponse>(request)
                {
                    StatusCode = HttpStatusCode.OK,
                    Data = new ScryfallSearchResponse(hits),
                });
            });
        var resolver = new FakeResolver { Cards = [Card("Leader", ["B"])] };
        var service = new CardDiscoveryService(provider, resolver, new FakeLoader(), new FakeCategoryKnowledgeReader());

        var result = await service.DiscoverAsync(Request);

        Assert.Equal(1, result.ScannedCount);
        var candidate = Assert.Single(result.Candidates);
        Assert.Equal("Griselbrand", candidate.Name);
        Assert.Equal("legal", candidate.CommanderLegality);
    }

    [Fact]
    public async Task DiscoverAsync_UnresolvedCommander_ThrowsInputException()
    {
        var fixture = new Fixture();
        fixture.Resolver.Cards = [];
        var ex = await Assert.ThrowsAsync<CardDiscoveryInputException>(() => fixture.Service.DiscoverAsync(Request));
        Assert.Contains("Leader", ex.Message);
        Assert.Null(fixture.Provider.Query);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscoverAsync_MissingCommanderIdentity_ThrowsInputException(bool nullResponse)
    {
        var fixture = new Fixture();
        fixture.Resolver.Cards = nullResponse ? null : [Card("Leader") with { ColorIdentity = null }];
        await Assert.ThrowsAsync<CardDiscoveryInputException>(() => fixture.Service.DiscoverAsync(Request));
    }

    [Fact]
    public async Task DiscoverAsync_DeckEntryWithoutOracleId_ExcludesHitWithOracleId()
    {
        await AssertDeckOwnedAsync("Sol Ring", Card("Sol Ring") with { OracleId = "oracle", Id = "printing" });
    }

    [Fact]
    public async Task DiscoverAsync_DeckHasFrontFaceOnly_ExcludesSplitHit()
    {
        await AssertDeckOwnedAsync("Fire", Card("Fire // Ice") with { CardFaces = [Face("Fire"), Face("Ice")] });
    }

    [Fact]
    public async Task DiscoverAsync_DeckHasBackFaceOnly_ExcludesTransformDfcHit()
    {
        await AssertDeckOwnedAsync("Insectile Aberration", Card("Delver of Secrets") with
        {
            CardFaces = [Face("Delver of Secrets"), Face("Insectile Aberration")]
        });
    }

    [Fact]
    public async Task DiscoverAsync_ExcludeOption_ExcludesByName()
    {
        var fixture = new Fixture(Card("Exclude Me"));
        AssertExcluded(await fixture.Service.DiscoverAsync(Request with { Exclude = ["exclude me"] }), "owned");
    }

    [Theory]
    [InlineData("LEGAL")]
    [InlineData("Legal")]
    public async Task DiscoverAsync_CommanderLegality_IsCaseInsensitive(string status)
    {
        var result = await DiscoverAsync(Card("Legal Card") with
        {
            Legalities = new Dictionary<string, string> { ["commander"] = status }
        });
        Assert.Single(result.Candidates);
    }

    [Fact]
    public async Task DiscoverAsync_MissingLegalities_ExcludedNotLegal()
        => AssertExcluded(await DiscoverAsync(Card("Illegal") with { Legalities = null }), "not-legal");

    [Fact]
    public async Task DiscoverAsync_BannedInCommander_ExcludedNotLegal()
        => AssertExcluded(await DiscoverAsync(Card("Banned") with
        {
            Legalities = new Dictionary<string, string> { ["commander"] = "banned" }
        }), "not-legal");

    [Fact]
    public async Task DiscoverAsync_NullColorIdentity_ExcludedNoColorIdentity()
        => AssertExcluded(await DiscoverAsync(Card("Unknown") with { ColorIdentity = null }), "no-color-identity");

    [Fact]
    public async Task DiscoverAsync_OffColorHit_ExcludedOffColor()
        => AssertExcluded(await DiscoverAsync(Card("Off Color", ["G"])), "off-color");

    [Fact]
    public async Task DiscoverAsync_ColorlessHit_Accepted()
        => Assert.Single((await DiscoverAsync(Card("Colorless", []))).Candidates);

    [Fact]
    public async Task DiscoverAsync_ReversibleCardWithoutBounds_ExcludedNoManaValue()
        => AssertExcluded(await DiscoverAsync(Card("Reversible") with { Layout = "reversible_card" }), "no-mana-value");

    [Fact]
    public async Task DiscoverAsync_ZeroManaValueHit_AcceptedAsZero()
    {
        var fixture = new Fixture(Card("Free Draw") with { Cmc = 0 });
        var result = await fixture.Service.DiscoverAsync(Request with { MinManaValue = 0, MaxManaValue = 0 });
        Assert.Equal(0d, Assert.Single(result.Candidates).ManaValue);
    }

    [Fact]
    public async Task DiscoverAsync_ManaValueOutOfRange_ExcludedManaValue()
    {
        var fixture = new Fixture(Card("Expensive") with { Cmc = 3 });
        AssertExcluded(await fixture.Service.DiscoverAsync(Request with { MaxManaValue = 2 }), "mana-value");
    }

    [Fact]
    public async Task Discover_TransformWithLandBack_IsKept()
    {
        var card = Card("Search // Land") with
        {
            TypeLine = "Legendary Enchantment // Legendary Land",
            Layout = "transform",
            CardFaces = [
                Face("Search") with { TypeLine = "Legendary Enchantment", OracleText = "Draw two cards." },
                Face("Land") with { TypeLine = "Legendary Land", OracleText = "{T}: Add {U}." }]
        };
        Assert.Single((await DiscoverAsync(card)).Candidates);
    }

    [Fact]
    public async Task Discover_LandFrontMdfc_ExcludedAsLand()
    {
        var card = Card("Pathway // Pathway Back") with
        {
            TypeLine = "Land // Land",
            Layout = "modal_dfc",
            CardFaces = [
                Face("Pathway") with { TypeLine = "Land", OracleText = "{T}: Add {U}." },
                Face("Pathway Back") with { TypeLine = "Land", OracleText = "{T}: Add {U}." }]
        };
        AssertExcluded(await DiscoverAsync(card), "land");
    }

    [Fact]
    public async Task Discover_SpellFrontLandBackMdfc_KeptForInteraction()
    {
        var card = Card("Removal // Land") with
        {
            TypeLine = "Instant // Land",
            Layout = "modal_dfc",
            CardFaces = [
                Face("Removal") with { TypeLine = "Instant", OracleText = "Destroy target creature." },
                Face("Land") with { TypeLine = "Land", OracleText = "{T}: Add {U}." }]
        };
        var result = await new Fixture(card).Service.DiscoverAsync(Request with { RoleKey = "interaction-targeted" });
        Assert.Single(result.Candidates);
    }

    [Fact]
    public async Task Discover_TypeLand_DoesNotExcludeLandFront()
    {
        var card = Card("Island") with { TypeLine = "Land", OracleText = "{T}: Add {U}." };
        var result = await new Fixture(card).Service.DiscoverAsync(Request with { TypeLine = "LaNd", RoleKey = "ramp" });
        AssertExcluded(result, "role-mismatch");
    }

    [Fact]
    public async Task DiscoverAsync_WrongType_ExcludedType()
    {
        var fixture = new Fixture(Card("Instant"));
        AssertExcluded(await fixture.Service.DiscoverAsync(Request with { TypeLine = "Creature" }), "type");
    }

    [Fact]
    public async Task DiscoverAsync_MinAboveMax_ThrowsInputException()
        => await AssertInvalidAsync(Request with { MinManaValue = 3, MaxManaValue = 2 });

    [Fact]
    public async Task DiscoverAsync_DeckWithThreeCommanders_ThrowsInputException()
    {
        var fixture = new Fixture();
        fixture.Loader.Entries = [Entry("Leader", "commander"), Entry("Second", "commander"), Entry("Third", "commander")];
        await Assert.ThrowsAsync<CardDiscoveryInputException>(() => fixture.Service.DiscoverAsync(DeckRequest));
        Assert.Equal(0, fixture.Resolver.Calls);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task DiscoverAsync_BlankOracleText_ThrowsInputException(string oracleText)
        => await AssertInvalidAsync(Request with { OracleText = oracleText });

    [Fact]
    public async Task DiscoverAsync_OracleTextWithQuote_ThrowsInputException()
        => await AssertInvalidAsync(Request with { OracleText = "draw \"card" });

    [Fact]
    public async Task DiscoverAsync_ClassifierDisagrees_ExcludedRoleMismatch()
        => AssertExcluded(await DiscoverAsync(Card("Blank") with { OracleText = "Do nothing." }), "role-mismatch");

    [Fact]
    public async Task DiscoverAsync_CommanderRows_PopulateCountsCategoriesLegalityAndEvidence()
    {
        var fixture = new Fixture(Card("Crowd Favorite"));
        fixture.Knowledge.CommanderRows = [new("Value", "crowd favorite", 3, 2), new("Draw", "Crowd Favorite", 5, 4)];
        var candidate = Assert.Single((await fixture.Service.DiscoverAsync(Request)).Candidates);
        Assert.Equal(8, candidate.CommanderObservationCount);
        Assert.Equal(4, candidate.MaxCategoryDeckCount);
        Assert.Equal(new[] { "Draw", "Value" }, candidate.CommanderCategories);
        Assert.Equal("legal", candidate.CommanderLegality);
        Assert.Equal(new[] { "scryfall-otag:draw", "classifier:draw", "commander-category:Draw",
            "commander-category:Value", "commander-observations:8" }, candidate.Evidence);
    }

    [Fact]
    public async Task DiscoverAsync_FrontFaceHarvestedRows_PopulateCategoriesAndEvidence()
    {
        var fixture = new Fixture(Card("Front // Back") with { CardFaces = [Face("Front"), Face("Back")] });
        fixture.Knowledge.CommanderRows = [new("Draw", "Front", 3, 2)];

        var candidate = Assert.Single((await fixture.Service.DiscoverAsync(Request)).Candidates);

        Assert.Equal(new[] { "Draw" }, candidate.CommanderCategories);
        Assert.Equal(3, candidate.CommanderObservationCount);
        Assert.Equal(2, candidate.MaxCategoryDeckCount);
        Assert.Contains("commander-category:Draw", candidate.Evidence);
        Assert.Contains("commander-observations:3", candidate.Evidence);
    }

    [Fact]
    public async Task DiscoverAsync_FullNameHarvestedRows_PopulateCategoriesAndEvidence()
    {
        var fixture = new Fixture(Card("Front // Back") with { CardFaces = [Face("Front"), Face("Back")] });
        fixture.Knowledge.CommanderRows = [new("Draw", "Front // Back", 3, 2)];

        var candidate = Assert.Single((await fixture.Service.DiscoverAsync(Request)).Candidates);

        Assert.Equal(new[] { "Draw" }, candidate.CommanderCategories);
        Assert.Equal(3, candidate.CommanderObservationCount);
        Assert.Equal(2, candidate.MaxCategoryDeckCount);
        Assert.Contains("commander-category:Draw", candidate.Evidence);
        Assert.Contains("commander-observations:3", candidate.Evidence);
    }

    [Fact]
    public async Task DiscoverAsync_HarvestedRowMatchesMultipleAliases_CountsRowOnce()
    {
        var fixture = new Fixture(Card("Front // Back") with { CardFaces = [Face("Front"), Face("Back")] });
        fixture.Knowledge.CommanderRows = [new("Draw", "Front // Back", 3, 2)];

        var candidate = Assert.Single((await fixture.Service.DiscoverAsync(Request)).Candidates);

        Assert.Equal(3, candidate.CommanderObservationCount);
        Assert.Single(candidate.CommanderCategories);
        Assert.Contains("commander-observations:3", candidate.Evidence);
    }

    [Fact]
    public async Task DiscoverAsync_CommanderCategories_FeedClassifier()
    {
        var fixture = new Fixture(Card("Crowd Removal") with { OracleText = "Do nothing." });
        fixture.Knowledge.CommanderRows = [new("Removal", "Crowd Removal", 1, 1)];
        var candidate = Assert.Single((await fixture.Service.DiscoverAsync(Request with { RoleKey = "interaction-targeted" })).Candidates);
        Assert.Contains("interaction-targeted", candidate.Roles);
    }

    [Fact]
    public async Task DiscoverAsync_NoCommanderRows_WarnsAndStillReturnsCandidates()
    {
        var result = await DiscoverAsync(Card("Draw"));
        Assert.Single(result.Candidates);
        Assert.Contains("no harvested category evidence for Leader", result.Warnings);
    }

    [Fact]
    public async Task DiscoverAsync_PartnerCommanders_WarnsPooledEvidence()
    {
        var fixture = new Fixture(Card("Draw"));
        fixture.Resolver.Cards = [Card("Leader"), Card("Partner")];
        fixture.Knowledge.CommanderRows = [new("Draw", "Draw", 2, 1)];
        var result = await fixture.Service.DiscoverAsync(Request with { CommanderNames = ["Leader", "Partner"] });
        Assert.Contains("partner evidence is pooled from single-commander harvests, not pair-specific", result.Warnings);
        Assert.Equal(4, Assert.Single(result.Candidates).CommanderObservationCount);
    }

    [Fact]
    public async Task DiscoverAsync_ShuffledHitsWithTiesAndDuplicatePrintings_SameOrderAndRepresentative()
    {
        ScryfallCard[] hits = [Card("Beta") with { Id = "z", OracleId = "b" },
            Card("Alpha") with { Id = "z", OracleId = "a" }, Card("Alpha") with { Id = "a", OracleId = "a" },
            Card("Alpha") with { Id = null, OracleId = "a" }];
        var first = await new Fixture(hits).Service.DiscoverAsync(Request);
        var second = await new Fixture(hits.Reverse().ToArray()).Service.DiscoverAsync(Request);
        Assert.Equal(new (string Name, string? ScryfallId)[] { ("Alpha", "a"), ("Beta", "z") }, first.Candidates.Select(c => (c.Name, c.ScryfallId)));
        Assert.Equal(first.Candidates.Select(c => (c.Name, c.ScryfallId)), second.Candidates.Select(c => (c.Name, c.ScryfallId)));
        Assert.Equal(4, first.ScannedCount);
    }

    [Fact]
    public async Task DiscoverAsync_LimitApplied_AfterRanking()
    {
        var fixture = new Fixture(Card("A"), Card("Z") with { Cmc = 5 });
        fixture.Knowledge.CommanderRows = [new("Draw", "Z", 2, 1)];
        var result = await fixture.Service.DiscoverAsync(Request with { Limit = 1 });
        Assert.Equal("Z", Assert.Single(result.Candidates).Name);
        Assert.Equal(2, result.ScannedCount);
    }

    [Fact]
    public async Task DiscoverAsync_UnknownRole_ThrowsInputException()
        => await AssertInvalidAsync(Request with { RoleKey = "lands" });

    [Fact]
    public async Task DiscoverAsync_ProviderTruncated_WarnsNotExhaustive()
    {
        var fixture = new Fixture(Card("Draw"));
        fixture.Provider.Truncated = true;
        var result = await fixture.Service.DiscoverAsync(Request);
        Assert.True(result.SearchTruncated);
        Assert.Contains("search stopped at 2 pages; results are not exhaustive", result.Warnings);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    public async Task DiscoverAsync_InvalidLimit_ThrowsInputException(int limit)
        => await AssertInvalidAsync(Request with { Limit = limit });

    [Theory]
    [InlineData("Instant Sorcery", null)]
    [InlineData(null, "draw\\card")]
    [InlineData("", null)]
    public async Task DiscoverAsync_InvalidQueryText_ThrowsInputException(string? type, string? oracle)
        => await AssertInvalidAsync(Request with { TypeLine = type, OracleText = oracle });

    [Fact]
    public async Task DiscoverAsync_InvalidContextOrBounds_ThrowsInputException()
    {
        await AssertInvalidAsync(Request with { CommanderNames = [] });
        await AssertInvalidAsync(Request with { DeckSource = "deck" });
        await AssertInvalidAsync(Request with { CommanderNames = ["A", "B", "C"] });
        await AssertInvalidAsync(Request with { MinManaValue = -1 });
        await AssertInvalidAsync(Request with { MaxManaValue = -1 });
    }

    [Fact]
    public async Task DiscoverAsync_DeckWithoutCommanders_ThrowsInputException()
    {
        var fixture = new Fixture();
        await Assert.ThrowsAsync<CardDiscoveryInputException>(() => fixture.Service.DiscoverAsync(DeckRequest));
    }

    [Fact]
    public async Task DiscoverAsync_SideAndMaybeBoards_NotExcluded()
    {
        var fixture = new Fixture(Card("Maybe"), Card("Side"));
        fixture.Loader.Entries = [Entry("Leader", "commander"), Entry("Maybe", "maybeboard"), Entry("Side", "sideboard")];
        Assert.Equal(2, (await fixture.Service.DiscoverAsync(DeckRequest)).Candidates.Count);
    }

    [Fact]
    public async Task DiscoverAsync_CommanderInput_UsesResolvedName()
    {
        var fixture = new Fixture();
        var result = await fixture.Service.DiscoverAsync(Request with { CommanderNames = ["  lEaDeR  "] });
        Assert.Equal(new[] { "Leader" }, fixture.Knowledge.RequestedNames);
        Assert.Equal(new[] { "Leader" }, result.CommanderNames);
        Assert.Contains("no harvested category evidence for Leader", result.Warnings);
    }

    [Fact]
    public async Task DiscoverAsync_Ranking_MaxCategoryDeckCountBreaksObservationTie()
    {
        var fixture = new Fixture(Card("Alpha"), Card("Zulu"));
        fixture.Knowledge.CommanderRows = [new("Draw", "Alpha", 2, 1), new("Draw", "Zulu", 2, 2)];
        var result = await fixture.Service.DiscoverAsync(Request);
        Assert.Equal(new[] { "Zulu", "Alpha" }, result.Candidates.Select(candidate => candidate.Name));
    }

    [Fact]
    public async Task DiscoverAsync_Ranking_EvidenceCountBreaksDeckCountTie()
    {
        var fixture = new Fixture(Card("Alpha"), Card("Zulu"));
        fixture.Knowledge.CommanderRows = [new("Draw", "Alpha", 2, 1),
            new("Draw", "Zulu", 1, 1), new("Value", "Zulu", 1, 1)];
        var result = await fixture.Service.DiscoverAsync(Request);
        Assert.Equal(new[] { "Zulu", "Alpha" }, result.Candidates.Select(candidate => candidate.Name));
    }

    [Fact]
    public async Task DiscoverAsync_Ranking_ManaValueBreaksEvidenceTie()
    {
        var fixture = new Fixture(Card("Alpha") with { Cmc = 2 }, Card("Zulu") with { Cmc = 1 });
        var result = await fixture.Service.DiscoverAsync(Request);
        Assert.Equal(new[] { "Zulu", "Alpha" }, result.Candidates.Select(candidate => candidate.Name));
    }

    [Fact]
    public async Task DiscoverAsync_DuplicateResolvedCommanders_ThrowsInputException()
    {
        var fixture = new Fixture();
        var exception = await Assert.ThrowsAsync<CardDiscoveryInputException>(() =>
            fixture.Service.DiscoverAsync(Request with { CommanderNames = ["Leader", "  lEaDeR  "] }));
        Assert.Equal("Duplicate commander: Leader", exception.Message);
    }

    [Theory]
    [InlineData(false, "Specify commander names or a deck source.")]
    [InlineData(true, "Specify either commander names or a deck source, not both.")]
    public async Task DiscoverAsync_InvalidContext_UsesSpecificMessage(bool both, string message)
    {
        var fixture = new Fixture();
        var request = both ? Request with { DeckSource = "deck" } : Request with { CommanderNames = [] };
        var exception = await Assert.ThrowsAsync<CardDiscoveryInputException>(() => fixture.Service.DiscoverAsync(request));
        Assert.Equal(message, exception.Message);
    }

    private static CardDiscoveryRequest DeckRequest => Request with { CommanderNames = [], DeckSource = "deck" };

    private static async Task AssertDeckOwnedAsync(string name, ScryfallCard hit)
    {
        var fixture = new Fixture(hit);
        fixture.Loader.Entries = [Entry("Leader", "commander"), Entry(name, "mainboard")];
        AssertExcluded(await fixture.Service.DiscoverAsync(DeckRequest), "owned");
    }

    private static async Task AssertInvalidAsync(CardDiscoveryRequest request)
    {
        var fixture = new Fixture();
        await Assert.ThrowsAsync<CardDiscoveryInputException>(() => fixture.Service.DiscoverAsync(request));
        Assert.Equal(0, fixture.Resolver.Calls);
        Assert.Equal(0, fixture.Loader.Calls);
        Assert.Null(fixture.Provider.Query);
    }

    private static Task<CardDiscoveryResult> DiscoverAsync(ScryfallCard hit)
        => new Fixture(hit).Service.DiscoverAsync(Request);

    private static void AssertExcluded(CardDiscoveryResult result, string reason)
    {
        Assert.Empty(result.Candidates);
        Assert.Equal(1, result.ScannedCount);
        Assert.Equal(1, Assert.Single(result.ExcludedCounts).Value);
        Assert.Equal(1, result.ExcludedCounts[reason]);
    }

    private static DeckEntry Entry(string name, string board)
        => new() { Name = name, NormalizedName = name, Quantity = 1, Board = board };

    private static ScryfallCard Card(string name, IReadOnlyList<string>? identity = null)
        => new(name, "{U}", "Instant", "Draw two cards.", null, null, [], identity ?? ["U"], null, null, null,
            Cmc: 1, Legalities: new Dictionary<string, string> { ["commander"] = "legal" });

    private static ScryfallCardFace Face(string name) => new(name, null, null, null, null, null);

    private sealed class FakeCategoryKnowledgeReader : ICategoryKnowledgeReader
    {
        public IReadOnlyList<CategoryKnowledgeRow> CommanderRows { get; set; } = [];
        public List<string> RequestedNames { get; } = [];
        public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default)
        {
            RequestedNames.Add(commanderName);
            return Task.FromResult(CommanderRows);
        }
        public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, int maxRows, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetProcessedDeckCountAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetCommanderDeckCountAsync(string commanderName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> GetCategoriesAsync(string cardName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsAsync(string cardName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(IReadOnlyCollection<string> cardNames, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(IReadOnlyCollection<string> cardNames, CategoryLookupOptions options, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        /// <inheritdoc/>
        public Task<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>> GetBoardRolesForNamesAsync(
            IReadOnlyCollection<string> cardNames, string board, CategoryLookupOptions? options = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<CardDeckTotals> GetCardDeckTotalsAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Fixture(params ScryfallCard[] hits)
    {
        public FakeProvider Provider { get; } = new(hits);
        public FakeResolver Resolver { get; } = new();
        public FakeLoader Loader { get; } = new();
        public FakeCategoryKnowledgeReader Knowledge { get; } = new();
        public CardDiscoveryService Service => new(Provider, Resolver, Loader, Knowledge);
    }

    private sealed class FakeProvider(IReadOnlyList<ScryfallCard> hits) : ICardDiscoveryProvider
    {
        public DiscoveryQuery? Query { get; private set; }
        public bool Truncated { get; set; }
        public string? ExecutedQuery { get; set; }
        public Task<DiscoverySearchPage> SearchAsync(DiscoveryQuery query, CancellationToken cancellationToken = default)
        {
            Query = query;
            return Task.FromResult(new DiscoverySearchPage(hits, Truncated, ExecutedQuery ?? DiscoveryQueryBuilder.Build(query, CommanderRuleset.LoadEmbedded().BanRuleset)));
        }
    }

    private sealed class FakeResolver : ICommanderCardSearch
    {
        public IReadOnlyList<ScryfallCard>? Cards { get; set; } = [Card("Leader")];
        public int Calls { get; private set; }

        public Task<IReadOnlyList<ScryfallCard>?> SearchFallbackCardsAsync(IReadOnlyList<string> cardNames, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Cards);
        }
    }

    private sealed class FakeLoader : IDeckCommanderLoader
    {
        public List<DeckEntry> Entries { get; set; } = [];
        public int Calls { get; private set; }

        public Task<DeckSourceLoadResult> LoadFromSourceAsync(string deckSource, UnrecognizedPasteBehavior unrecognizedBehavior, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new DeckSourceLoadResult(Entries, null));
        }
    }
}
