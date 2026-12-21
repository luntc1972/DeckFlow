using System.Text.Json;
using DeckFlow.Core.OracleTags;
using Xunit;

namespace DeckFlow.Core.Tests.OracleTags;

public sealed class OracleTagCardIndexTests
{
    private static readonly Guid CardId = Guid.Parse("92eed395-62ca-4293-882b-8565c40daab5");
    private static readonly Guid NoiseRootId = Guid.Parse("1adda1a4-e23d-4212-a4da-58303a20e00c");
    private static readonly DateTimeOffset GeneratedAt = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private const string SourceUpdatedAt = "2026-12-20T00:00:00Z";

    [Fact]
    public void Build_NormalizesAndSortsTagsAcrossDuplicatePathsAndCycles()
    {
        var direct = Tag("renamed-slug", tagged: true) with { Label = "spot-removal" };
        var grandparent = Tag("interaction", [direct.Id]);
        var firstParent = Tag("spot removal", [grandparent.Id]);
        var secondParent = Tag("card_advantage", [grandparent.Id]);
        direct = direct with { ParentIds = [firstParent.Id, secondParent.Id] };

        var index = Build([direct, grandparent, firstParent, secondParent], out var dropped);

        Assert.Equal(new[] { "Card Advantage", "Interaction", "Spot Removal" }, index.Lookup("test card"));
        Assert.Equal(0, dropped);
    }

    [Fact]
    public void Build_DropsNoiseRootsDeepDescendantsMixedParentsAndCycleSlugs()
    {
        var clean = Tag("clean-parent");
        var root = Tag("renamed-root", [clean.Id], tagged: true) with { Id = NoiseRootId };
        var child = Tag("unrelated-slug", [root.Id], tagged: true);
        var grandchild = Tag("mixed-parents", [child.Id, clean.Id], tagged: true);
        var cycleSlug = Tag("cycle-independent", [clean.Id], tagged: true);
        var kept = Tag("kept", tagged: true);

        var index = Build([root, child, grandchild, cycleSlug, clean, kept], out var dropped);

        Assert.Equal(new[] { "Kept" }, index.Lookup("Test Card"));
        Assert.Equal(4, dropped);
    }

    [Fact]
    public void Build_KeepsDescendantsOfCycleSlugWhenNoNoiseRootIsAnAncestor()
    {
        var clean = Tag("clean");
        var cycleSlug = Tag("cycle-independent", [clean.Id]);
        var kept = Tag("kept", [cycleSlug.Id], tagged: true);

        var index = Build([clean, cycleSlug, kept], out _);

        Assert.Equal(new[] { "Clean", "Kept" }, index.Lookup("Test Card"));
    }

    [Fact]
    public void Load_RoundTripsFullNamesAndDerivesCaseInsensitiveFaceAliases()
    {
        var index = Build([Tag("spot-removal", tagged: true)], out _, "Front // Back");
        var path = Path.GetTempFileName();
        try
        {
            var json = OracleTagCardIndexJson.Serialize(index);
            using var document = JsonDocument.Parse(json);
            Assert.Equal("Front // Back",
                Assert.Single(document.RootElement.GetProperty("cards").EnumerateObject()).Name);
            File.WriteAllText(path, json);

            Assert.Equal(OracleTagCardIndexLoadStatus.Ok, OracleTagCardIndexJson.Load(path, out var loaded));
            Assert.NotNull(loaded);
            Assert.Equal(GeneratedAt, loaded.GeneratedAtUtc);
            Assert.Equal(SourceUpdatedAt, loaded.SourceUpdatedAt);
            foreach (var name in new[] { "front // back", "FRONT", "back" })
            {
                Assert.Equal(new[] { "Spot Removal" }, loaded.Lookup(name));
            }
            Assert.Empty(loaded.Lookup("Unknown Card"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Lookup_PaddedExactName_FindsCard()
    {
        var index = Build([Tag("ramp", tagged: true)], out _, "Test Card");

        Assert.Equal(["Ramp"], index.Lookup("  Test Card  "));
    }

    [Fact]
    public void Lookup_LoneSurrogate_ReturnsNoTags()
    {
        var index = Build([Tag("ramp", tagged: true)], out _, "Círdan the Shipwright");

        Assert.Empty(index.Lookup("\uD800"));
    }

    [Fact]
    public void Lookup_UnaccentedFullName_FindsAccentedCard()
    {
        var index = Build([Tag("ramp", tagged: true)], out _, "Círdan the Shipwright");

        Assert.Equal(["Ramp"], index.Lookup(" CIRDAN THE SHIPWRIGHT "));
    }

    [Fact]
    public void Lookup_UnaccentedFaceName_FindsAccentedFace()
    {
        var index = Build([Tag("ramp", tagged: true)], out _, "Dáin of the Ancient Halls // Back");

        Assert.Equal(["Ramp"], index.Lookup("Dain of the Ancient Halls"));
    }

    [Fact]
    public void Lookup_ExactMatchWinsAndFoldedCollisionMergesTags()
    {
        var otherId = Guid.NewGuid();
        var tags = new[]
        {
            Tag("ramp", tagged: true),
            new OracleTag(Guid.NewGuid(), "draw", [], [], [new OracleTagging(otherId, "1")])
        };
        var names = new Dictionary<Guid, string>
        {
            [CardId] = "Dáin",
            [otherId] = "Däin // Back"
        };
        var index = OracleTagCardIndexBuilder.Build(tags, names, GeneratedAt, SourceUpdatedAt, out _);

        Assert.Equal(["Ramp"], index.Lookup("dáin"));
        Assert.Equal(["Draw"], index.Lookup("däin"));
        Assert.Equal(["Draw", "Ramp"], index.Lookup("Dain"));
    }

    [Fact]
    public void Load_ReportsMissingFile()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "index.json");

        Assert.Equal(OracleTagCardIndexLoadStatus.Missing, OracleTagCardIndexJson.Load(path, out var index));
        Assert.Null(index);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"schemaVersion":2,"generatedAtUtc":"2026-12-20T12:00:00Z","sourceUpdatedAt":"source","tags":[],"cards":{}}""")]
    [InlineData("""{"schemaVersion":1,"generatedAtUtc":"2026-12-20T12:00:00Z","sourceUpdatedAt":"source","tags":["Draw"],"cards":{"Test Card":[1]}}""")]
    [InlineData("""{"schemaVersion":1,"generatedAtUtc":"2026-12-20T12:00:00Z","sourceUpdatedAt":"source","tags":["Draw","Ramp"],"cards":{"Test Card":[1,0]}}""")]
    [InlineData("""{"schemaVersion":1,"generatedAtUtc":"2026-12-20T12:00:00Z","sourceUpdatedAt":"source","tags":["Draw","Ramp"],"cards":{"Test Card":[0,0]}}""")]
    [InlineData("""{"schemaVersion":1,"generatedAtUtc":"2026-12-20T12:00:00Z","sourceUpdatedAt":"source","tags":["Ramp","Draw"],"cards":{"Test Card":[0,1]}}""")]
    public void Load_ReportsInvalidSnapshot(string json)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, json);
            Assert.Equal(OracleTagCardIndexLoadStatus.Invalid, OracleTagCardIndexJson.Load(path, out var index));
            Assert.Null(index);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Parse_ReadsLabelAndAcceptsNullRelationships()
    {
        using var reader = new StringReader("""
            {"id":"1adda1a4-e23d-4212-a4da-58303a20e00c","slug":"slug","label":"Display Label","parent_ids":null,"child_ids":null,"taggings":[]}
            """);

        var tag = Assert.Single(OracleTagBulkParser.Parse(reader));

        Assert.Equal("Display Label", tag.Label);
        Assert.Empty(tag.ParentIds);
        Assert.Empty(tag.ChildIds);
    }

    private static OracleTagCardIndex Build(IReadOnlyList<OracleTag> tags, out int dropped, string name = "Test Card") =>
        OracleTagCardIndexBuilder.Build(tags, new Dictionary<Guid, string> { [CardId] = name },
            GeneratedAt, SourceUpdatedAt, out dropped);

    private static OracleTag Tag(string slug, IReadOnlyList<Guid>? parents = null, bool tagged = false) =>
        new(Guid.NewGuid(), slug, parents ?? [], [], tagged ? [new OracleTagging(CardId, "1")] : []);
}
