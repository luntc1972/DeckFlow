using System.Text.Json;
using DeckFlow.CLI.ScryfallBulk;
using DeckFlow.Core.OracleTags;
using DeckFlow.Core.Tests.ScryfallBulk;
using Xunit;

namespace DeckFlow.Core.Tests.OracleTags;

public sealed class OracleTagRoleFilterTests
{
    private static readonly Guid CardId = Guid.Parse("0d0516f8-9149-4e79-8dd7-09171daed8f6");
    private static readonly Guid Root = Guid.Parse("1b770d4e-29a7-4124-b867-78aef48d6d22");
    private static readonly Guid Child = Guid.Parse("67134ff8-c61e-4ce3-9c67-1c226d47bd84");
    private static readonly Guid Other = Guid.Parse("1be6aad7-1d17-46cd-9dab-188bda5835d5");
    private static readonly string[] RoleOrder = ["draw", "tutor"];

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Parse_MissingFilters_DefaultsToEmpty(int version)
    {
        var map = OracleTagRoleMap.Parse($$"""{"version":{{version}},"entries":[],"denyTagIds":[]}""");
        Assert.Empty(map.RoleFilters);
    }

    [Fact]
    public void Parse_RoleFilters_RoundTrip()
    {
        var map = OracleTagRoleMap.Parse($$"""
            {
              "version": 3,
              "entries": [],
              "denyTagIds": [],
              "roleFilters": [
                { "roleKey": "tutor", "filter": "partner-with-fetch",
                  "onlyWhenSourcesWithin": ["{{Child}}"], "reason": "Named partner" },
                { "roleKey": "draw", "filter": "cycling-only-draw", "reason": "Only cycling" }
              ]
            }
            """);

        var roundTrip = OracleTagRoleMap.Parse(JsonSerializer.Serialize(map, JsonSerializerOptions.Web));
        Assert.Collection(roundTrip.RoleFilters,
            partner =>
            {
                Assert.Equal(("tutor", "partner-with-fetch", "Named partner"), (partner.RoleKey, partner.Filter, partner.Reason));
                Assert.Equal(Child, Assert.Single(partner.OnlyWhenSourcesWithin));
            },
            cycling =>
            {
                Assert.Equal(("draw", "cycling-only-draw", "Only cycling"), (cycling.RoleKey, cycling.Filter, cycling.Reason));
                Assert.Empty(cycling.OnlyWhenSourcesWithin);
            });
    }

    [Fact]
    public void Parse_UnknownFilter_Throws()
    {
        const string json = """
            {"version":3,"entries":[],"denyTagIds":[],
             "roleFilters":[{"roleKey":"tutor","filter":"unknown","reason":"Test"}]}
            """;

        Assert.Contains("unknown", Assert.Throws<OracleTagMapException>(() => OracleTagRoleMap.Parse(json)).Message);
    }

    [Fact]
    public void Build_ValidatesFilterRoleAndSource()
    {
        var unknownRole = Map(new("unknown-role", "partner-with-fetch", [], "Test"));
        Assert.Contains("unknown-role", Assert.Throws<OracleTagMapException>(() =>
            Attribute(unknownRole, Facts("Partner with", ""))).Message);

        var missingSource = Map(new("tutor", "partner-with-fetch", [Other], "Test"));
        Assert.Contains(Other.ToString(), Assert.Throws<OracleTagMapException>(() =>
            Attribute(missingSource, Facts("Partner with", ""))).Message);
    }

    [Theory]
    [InlineData("partner-with-fetch", "PaRtNeR WiTh", "Partner with Test", true)]
    [InlineData("partner-with-fetch", "Partner", "", false)]
    [InlineData("opponent-library-search", "", "sEaRcH target opponent's LIBRARY for a card.", true)]
    [InlineData("opponent-library-search", "", "Search that player's library for a card.", true)]
    [InlineData("opponent-library-search", "", "\u017Fearch an opponent's l\u0130brary.", true)]
    [InlineData("opponent-library-search", "", "Search an opponent's library. Search your l\u0131brary.", false)]
    [InlineData("opponent-library-search", "", "Search each opponent's library.\nSEARCH YOUR LIBRARY.", false)]
    [InlineData("opponent-library-search", "", "Search an opponent's library.\nSearches their OWNER'S library.", false)]
    [InlineData("opponent-library-search", "", "Search your library.", false)]
    [InlineData("landcycling-only-search", "Artifact landcycling", "Artifact landcycling {2}", true)]
    [InlineData("landcycling-only-search", "Plainscycling", "Plainscycling {2}", true)]
    [InlineData("landcycling-only-search", "Islandcycling", "Islandcycling {2}", true)]
    [InlineData("landcycling-only-search", "Swampcycling", "Swampcycling {2}", true)]
    [InlineData("landcycling-only-search", "Mountaincycling", "Mountaincycling {2}", true)]
    [InlineData("landcycling-only-search", "Forestcycling", "Forestcycling {2}", true)]
    [InlineData("landcycling-only-search", "Desertcycling", "Desertcycling {2}", true)]
    [InlineData("landcycling-only-search", "Wizardcycling", "Wizardcycling {2}", false)]
    [InlineData("landcycling-only-search", "Landcycling", "Landcycling {2}\n(You may\nsearch your library.)", true)]
    [InlineData("landcycling-only-search", "Landcycling", "Landcycling {2}\nSearch your library.", false)]
    [InlineData("cycling-only-draw", "CYCLING", "Cycling {2}\n(You may\nDraw a card.)", true)]
    [InlineData("cycling-only-draw", "Cycling", "Whenever you cycle or discard a card, draw a card.\nCycling {2}", false)]
    [InlineData("cycling-only-draw", "Cycling", "Cycling {2}\nA card is DRAWN.", false)]
    [InlineData("cycling-only-draw", "", "", false)]
    public void Build_AppliesCanonicalPredicate(string filter, string keyword, string text, bool removed)
    {
        var role = filter == "cycling-only-draw" ? "draw" : "tutor";
        var map = Map(new(role, filter, [], "Test"));
        var result = Attribute(map, Facts(keyword, text));

        Assert.Equal(!removed, result.Sources.ContainsKey(CardId));
        if (removed)
            Assert.Equal(new OracleTagFilteredRole(CardId, role, filter), Assert.Single(result.FilteredRoles));
        else
            Assert.Empty(result.FilteredRoles);
    }

    [Fact]
    public void Build_ScopedFilterAcceptsDescendantButKeepsRoleWithAdditionalSource()
    {
        var map = Map(new("tutor", "partner-with-fetch", [Child], "Test"));
        var facts = Facts("Partner with", "");
        Assert.Single(Attribute(map, facts).FilteredRoles);

        var extraTag = new OracleTag(Other, "other", [], [], [new(CardId, "median")]);
        var both = map with { Entries = [.. map.Entries, new(Other, "other", "tutor", false)] };
        var result = OracleTagRoleIndexBuilder.BuildAttribution([.. Tags(), extraTag], both, RoleOrder, facts);

        Assert.Empty(result.FilteredRoles);
        Assert.Equal(2, result.Sources[CardId]["tutor"].Count);
    }

    [Fact]
    public void Build_OverrideAddRestoresFilteredRole()
    {
        var map = Map(new("tutor", "partner-with-fetch", [], "Test")) with
        {
            RoleOverrides = [new(CardId, "Test Card", ["tutor"], [], "Restored by override")]
        };

        var result = Attribute(map, Facts("Partner with", ""));
        Assert.Single(result.FilteredRoles);
        Assert.Null(Assert.Single(result.Sources[CardId]["tutor"]));
        Assert.Equal("tutor", Assert.Single(result.ToIndex(RoleOrder, "2026-12-11", "timestamp", 3).Roles[CardId]));
    }

    [Fact]
    public void Build_MissingFactsKeepsBothRolesAndCountsCardOnce()
    {
        var map = Map(new("tutor", "partner-with-fetch", [Child], "Test")) with
        {
            Entries = [new(Root, "root", "tutor", true), new(Root, "root", "draw", true)],
            RoleFilters = [new("tutor", "partner-with-fetch", [Child], "Test"), new("draw", "cycling-only-draw", [], "Test")]
        };

        var result = Attribute(map, new Dictionary<Guid, OracleTagCardFacts>());
        Assert.Equal(CardId, Assert.Single(result.MissingCardFacts));
        Assert.Empty(result.FilteredRoles);
        Assert.Equal(RoleOrder, result.Sources[CardId].Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Build_MissingLookupThrows()
    {
        var map = Map(new("tutor", "partner-with-fetch", [], "Test"));
        Assert.Throws<OracleTagMapException>(() => OracleTagRoleIndexBuilder.Build(Tags(), map, RoleOrder, "2026-12-11", "timestamp"));
    }

    [Theory]
    [InlineData("\"oracle_text\":\"\",", "")]
    [InlineData("\"oracle_text\":null,", "Face one\nFace two")]
    [InlineData("", "Face one\nFace two")]
    public async Task ReadCards_NormalizesTextWithNullOnlyFaceFallback(string topLevel, string expected)
    {
        var content = $$"""
            {"oracle_id":"{{CardId}}","name":"Test Card",{{topLevel}}
             "card_faces":[{"oracle_text":"Face one"},{"oracle_text":"Face two"}],"keywords":["Cycling"]}
            """.ReplaceLineEndings("");
        var client = FakeBulkClient.ForOracleFixture("oracle_cards", content);
        var cache = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        try
        {
            var (path, _) = await ScryfallBulkCache.EnsureAsync(client, "oracle_cards", cache, false);
            var facts = new List<OracleTagCardFacts>();
            await foreach (var card in OracleCardBulkReader.ReadAsync(path, CancellationToken.None))
            {
                facts.AddRange(card.AllFacts());
            }

            var result = Assert.Single(facts);
            Assert.Equal(CardId, result.OracleId);
            Assert.Equal(expected, result.OracleText);
            Assert.Equal("Cycling", Assert.Single(result.Keywords));
        }
        finally
        {
            Directory.Delete(cache, recursive: true);
        }
    }

    [Theory]
    [InlineData("{}", true)]
    [InlineData("{\"oracle_id\":\"malformed\"}", true)]
    [InlineData("{\"oracle_id\":\"malformed\"}", false)]
    public async Task ReadCards_SkipsInvalidFaceOracleIdsAndRequiresAValidId(string invalidFace, bool includeValidIds)
    {
        var validFaces = includeValidIds ? $",{{\"oracle_id\":\"{CardId}\"}},{{\"oracle_id\":\"{CardId}\"}}" : "";
        var content = $$"""
            {"name":"Test Card","card_faces":[{{invalidFace}}{{validFaces}}]}
            """;
        var client = FakeBulkClient.ForOracleFixture("oracle_cards", content);
        var cache = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        try
        {
            var (path, _) = await ScryfallBulkCache.EnsureAsync(client, "oracle_cards", cache, false);
            await using var cards = OracleCardBulkReader.ReadAsync(path, CancellationToken.None).GetAsyncEnumerator();
            if (includeValidIds)
            {
                Assert.True(await cards.MoveNextAsync());
                Assert.Equal(CardId, Assert.Single(cards.Current.OracleIds));
                Assert.False(await cards.MoveNextAsync());
            }
            else
            {
                var exception = await Assert.ThrowsAsync<FormatException>(async () => { await cards.MoveNextAsync(); });
                Assert.Equal("Invalid oracle_id for Test Card.", exception.InnerException?.Message);
            }
        }
        finally
        {
            Directory.Delete(cache, recursive: true);
        }
    }

    private static OracleTagRoleMap Map(OracleTagRoleFilter filter) =>
        new(3, [new(Root, "root", filter.RoleKey, true)], []) { RoleFilters = [filter] };

    private static OracleTag[] Tags() =>
        [new(Root, "root", [], [Child], []), new(Child, "child", [Root], [], [new(CardId, "median")])];

    private static IReadOnlyDictionary<Guid, OracleTagCardFacts> Facts(string keyword, string text) =>
        new Dictionary<Guid, OracleTagCardFacts> { [CardId] = new(CardId, [keyword], text) };

    private static OracleTagRoleAttribution Attribute(OracleTagRoleMap map, IReadOnlyDictionary<Guid, OracleTagCardFacts> facts) =>
        OracleTagRoleIndexBuilder.BuildAttribution(Tags(), map, RoleOrder, facts);
}
