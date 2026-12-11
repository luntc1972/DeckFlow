using System.IO.Compression;
using DeckFlow.Core.OracleTags;
using Xunit;

namespace DeckFlow.Core.Tests.OracleTags;

/// <summary>Tests the oracle tag parser, role map, index builder, and JSON format.</summary>
public sealed class OracleTagTests
{
    private static readonly Guid SylvanLibrary = Guid.Parse("92eed395-62ca-4293-882b-8565c40daab5");
    private static readonly string[] Order = ["removal", "draw"];

    private static string FixturePath => Path.Combine(AppContext.BaseDirectory, "Fixtures", "OracleTags", "oracle-tags-sample.jsonl");

    private static IReadOnlyList<OracleTag> Sample()
    {
        using var reader = File.OpenText(FixturePath);
        return OracleTagBulkParser.Parse(reader);
    }

    private static OracleTagRoleIndex Build(IReadOnlyList<OracleTag> tags, OracleTagRoleMapEntry[] entries, Guid[]? denied = null)
    {
        return OracleTagRoleIndexBuilder.Build(tags, new(7, entries, denied ?? []), Order, "2026-12-10", "2026-12-10T22:00:31Z");
    }

    private static OracleTagRoleMapEntry Entry(OracleTag tag, bool descendants = true, string role = "draw")
        => new(tag.Id, tag.Slug, role, descendants);

    /// <summary>Verifies parse sample file returns tags and taggings.</summary>
    [Fact]
    public void Parse_SampleFile_ReturnsTagsAndTaggings()
    {
        var tags = Sample();
        Assert.Equal(24, tags.Count);
        Assert.Equal(17, tags.Sum(t => t.Taggings.Count));
        Assert.Contains(tags.Single(t => t.Slug == "draw-engine").Taggings, t => t.OracleId == SylvanLibrary && t.Weight == "median");
    }

    /// <summary>Verifies parse malformed line throws with line number.</summary>
    [Fact]
    public void Parse_MalformedLine_ThrowsWithLineNumber()
    {
        using var reader = new StringReader("\n  \n{invalid}");
        var error = Assert.Throws<FormatException>(() => OracleTagBulkParser.Parse(reader));
        Assert.Contains("line 3", error.Message);
    }

    /// <summary>Verifies parse gzip file sample file returns same tags.</summary>
    [Fact]
    public void ParseGzipFile_SampleFile_ReturnsSameTags()
    {
        var path = Path.GetTempFileName();
        try
        {
            using (var file = File.Create(path))
            using (var gzip = new GZipStream(file, CompressionMode.Compress))
            using (var source = File.OpenRead(FixturePath))
                source.CopyTo(gzip);
            Assert.Equal(Sample().Select(t => t.Id), OracleTagBulkParser.ParseGzipFile(path).Select(t => t.Id));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Verifies build include descendants assigns role from child tagging.</summary>
    [Fact]
    public void Build_IncludeDescendants_AssignsRoleFromChildTagging()
    {
        var tags = Sample();
        var draw = tags.Single(t => t.Slug == "draw");
        Assert.Empty(draw.Taggings);
        Assert.Equal(new[] { "draw" }, Build(tags, [Entry(draw)]).Roles[SylvanLibrary]);
    }

    /// <summary>Verifies build exclude descendants ignores child tagging.</summary>
    [Fact]
    public void Build_ExcludeDescendants_IgnoresChildTagging()
    {
        var tags = Sample();
        Assert.Empty(Build(tags, [Entry(tags.Single(t => t.Slug == "draw"), false)]).Roles);
    }

    /// <summary>Verifies build denied tag contributes no role.</summary>
    [Fact]
    public void Build_DeniedTag_ContributesNoRole()
    {
        var root = new OracleTag(Guid.Parse("00000000-0000-0000-0000-000000000001"), "root", [], [], []);
        var child = new OracleTag(Guid.Parse("00000000-0000-0000-0000-000000000002"), "child", [root.Id], [], [new(SylvanLibrary, "median")]);
        root = root with { ChildIds = [child.Id] };
        Assert.Empty(Build([root, child], [Entry(root), Entry(child)], [child.Id]).Roles);
        Assert.Equal(new[] { "draw" }, Build([root, child], [Entry(root)], [root.Id]).Roles[SylvanLibrary]);
    }

    /// <summary>Verifies build unresolved mapped tag id throws.</summary>
    [Fact]
    public void Build_UnresolvedMappedTagId_Throws()
    {
        var first = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var second = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var error = Assert.Throws<OracleTagMapException>(() => Build([], [new(first, "missing-first", "draw", true), new(second, "missing-second", "draw", true)]));
        Assert.Contains(first.ToString(), error.Message);
        Assert.Contains(second.ToString(), error.Message);
        Assert.Contains("missing-first", error.Message);
        Assert.Contains("missing-second", error.Message);
    }

    /// <summary>Verifies build role key not in order throws.</summary>
    [Fact]
    public void Build_RoleKeyNotInOrder_Throws()
    {
        var tags = Sample();
        Assert.Throws<OracleTagMapException>(() => Build(tags, [Entry(tags[0], role: "unknown")]));
    }

    /// <summary>Verifies build cyclic hierarchy terminates.</summary>
    [Fact]
    public async Task Build_CyclicHierarchy_Terminates()
    {
        var a = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var b = Guid.Parse("00000000-0000-0000-0000-000000000002");
        OracleTag first = new(a, "a", [b], [b, Guid.Empty], []);
        OracleTag second = new(b, "b", [a], [a], [new(SylvanLibrary, "strong")]);
        var index = await Task.Run(() => Build([first, second], [Entry(first)]))
            .WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new[] { "draw" }, index.Roles[SylvanLibrary]);
    }

    /// <summary>Verifies build output sorted and deterministic.</summary>
    [Fact]
    public void Build_Output_SortedAndDeterministic()
    {
        var first = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var second = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var third = Guid.Parse("00000000-0000-0000-0000-000000000003");
        OracleTag draw = new(Guid.Parse("00000000-0000-0000-0000-000000000004"), "draw", [], [],
            [new(third, "strong"), new(first, "strong"), new(second, "strong")]);
        OracleTag[] tags = [draw];
        OracleTagRoleMapEntry[] entries = [Entry(draw), Entry(draw, role: "removal"), Entry(draw)];
        var index = Build(tags, entries);
        Assert.Equal(3, index.Roles.Count);
        Assert.All(index.Roles.Values, roles => Assert.Equal(Order, roles));
        var json = OracleTagRoleIndexJson.Serialize(index);
        Assert.Equal(json, OracleTagRoleIndexJson.Serialize(Build([draw with { Taggings = draw.Taggings.Reverse().ToArray() }], entries.Reverse().ToArray())));
        Assert.EndsWith("\n", json);
        Assert.DoesNotContain("\r", json);
        var keys = index.Roles.Keys.Select(k => k.ToString("D")).OrderBy(k => k, StringComparer.Ordinal).ToArray();
        using var document = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(keys, document.RootElement.GetProperty("roles").EnumerateObject().Select(p => p.Name));
    }

    /// <summary>Verifies duplicate tag identifiers produce a named format error.</summary>
    [Fact]
    public void Build_DuplicateTagId_ThrowsNamingId()
    {
        var id = Guid.Parse("00000000-0000-0000-0000-000000000001");
        OracleTag first = new(id, "first", [], [], []);
        OracleTag second = new(id, "second", [], [], []);
        var error = Assert.Throws<FormatException>(() => Build([first, second], [Entry(first)]));
        Assert.Contains(id.ToString("D"), error.Message);
    }

    /// <summary>Verifies the exact serialized index format, including LF line endings.</summary>
    [Fact]
    public void Serialize_KnownIndex_MatchesGoldenText()
    {
        var index = new OracleTagRoleIndex(1, "2026-12-10", "2026-12-10T22:00:31Z", 7,
            new Dictionary<Guid, IReadOnlyList<string>> { [SylvanLibrary] = ["removal", "draw"] });
        const string expected = "{\n"
            + "  \"formatVersion\": 1,\n"
            + "  \"generated\": \"2026-12-10\",\n"
            + "  \"sourceUpdatedAt\": \"2026-12-10T22:00:31Z\",\n"
            + "  \"mapVersion\": 7,\n"
            + "  \"roles\": {\n"
            + "    \"92eed395-62ca-4293-882b-8565c40daab5\": [\n"
            + "      \"removal\",\n"
            + "      \"draw\"\n"
            + "    ]\n"
            + "  }\n"
            + "}\n";
        Assert.Equal(expected, OracleTagRoleIndexJson.Serialize(index));
    }

    /// <summary>Verifies json round trip loaded.</summary>
    [Fact]
    public void Json_RoundTrip_Loaded()
    {
        var tags = Sample();
        var original = Build(tags, [Entry(tags.Single(t => t.Slug == "draw"))]);
        var json = OracleTagRoleIndexJson.Serialize(original);
        Assert.Equal(OracleTagRoleIndexLoadStatus.Loaded, OracleTagRoleIndexJson.TryDeserialize(json, out var index));
        Assert.NotNull(index);
        Assert.Equal(json, OracleTagRoleIndexJson.Serialize(index));
    }

    /// <summary>Verifies json garbage corrupt.</summary>
    [Theory]
    [InlineData("not JSON")]
    [InlineData("{}")]
    [InlineData("{\"formatVersion\":1,\"roles\":null}")]
    public void Json_Garbage_Corrupt(string json)
    {
        Assert.Equal(OracleTagRoleIndexLoadStatus.Corrupt, OracleTagRoleIndexJson.TryDeserialize(json, out var index));
        Assert.Null(index);
    }

    /// <summary>Verifies json format version2 incompatible version.</summary>
    [Fact]
    public void Json_FormatVersion2_IncompatibleVersion()
    {
        Assert.Equal(OracleTagRoleIndexLoadStatus.IncompatibleVersion, OracleTagRoleIndexJson.TryDeserialize("{\"formatVersion\":2}", out var index));
        Assert.Null(index);
    }

    /// <summary>Verifies parse role map camel case loads entries and deny ids.</summary>
    [Fact]
    public void Parse_RoleMapCamelCase_LoadsEntriesAndDenyIds()
    {
        var map = OracleTagRoleMap.Parse("""
            {"version":7,"entries":[{"tagId":"00000000-0000-0000-0000-000000000001","slug":"draw","roleKey":"draw","includeDescendants":true}],"denyTagIds":["00000000-0000-0000-0000-000000000002"]}
            """);
        Assert.Equal(7, map.Version);
        Assert.Equal(new OracleTagRoleMapEntry(Guid.Parse("00000000-0000-0000-0000-000000000001"), "draw", "draw", true), Assert.Single(map.Entries));
        Assert.Equal(Guid.Parse("00000000-0000-0000-0000-000000000002"), Assert.Single(map.DenyTagIds));
    }
}
