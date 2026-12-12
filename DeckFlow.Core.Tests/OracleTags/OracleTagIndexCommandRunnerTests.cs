using System.Text.Json;
using DeckFlow.CLI;
using DeckFlow.CLI.ScryfallBulk;
using DeckFlow.Core.Tests.ScryfallBulk;
using Xunit;

namespace DeckFlow.Core.Tests.OracleTags;

public sealed class OracleTagIndexCommandRunnerTests : IDisposable
{
    private const string DrawTag = "0e87cf9c-591e-4f2a-b4fd-675021f120ae";
    private const string SylvanLibrary = "92eed395-62ca-4293-882b-8565c40daab5";
    private readonly string _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private string Output => Path.Combine(_root, "out");

    [Fact]
    public async Task Run_MissingGenerated_Returns1()
    {
        Assert.Equal(1, await Run(null));
        Assert.False(Directory.Exists(Output));
    }

    [Theory]
    [InlineData("2026-2-01")]
    [InlineData("2026-02-30")]
    public async Task Run_InvalidGenerated_Returns1(string generated)
    {
        Assert.Equal(1, await Run(generated));
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public async Task Run_SampleBulk_WritesSortedLfIndex()
    {
        Assert.Equal(0, await Run("2026-12-10", includeWincons: true));
        var json = File.ReadAllText(Path.Combine(Output, "latest.json"));
        Assert.DoesNotContain("\r", json);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal(1, root.GetProperty("formatVersion").GetInt32());
        Assert.Equal(7, root.GetProperty("mapVersion").GetInt32());
        Assert.Equal("2026-12-10", root.GetProperty("generated").GetString());
        Assert.Equal("2026-12-09T00:00:00Z", root.GetProperty("sourceUpdatedAt").GetString());
        var roles = root.GetProperty("roles");
        Assert.Equal(new[] { "ramp", "draw" }, roles.GetProperty(SylvanLibrary).EnumerateArray().Select(role => role.GetString()).ToArray());
        var ids = roles.EnumerateObject().Select(property => property.Name).ToArray();
        Assert.Equal(ids.OrderBy(id => id, StringComparer.Ordinal).ToArray(), ids);
    }

    [Fact]
    public async Task Run_MapSlugNotInBulk_Returns2_WritesNothing()
    {
        Assert.Equal(2, await Run("2026-12-10", Guid.Empty.ToString()));
        Assert.False(Directory.Exists(Output));
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("other")]
    public async Task Run_MapRoleKeyUnknown_Returns2_WritesNothing(string role)
    {
        Assert.Equal(2, await Run("2026-12-10", role: role));
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public async Task Run_MissingMap_Returns2_WritesNothing()
    {
        Assert.Equal(2, await OracleTagIndexCommandRunner.RunAsync("2026-12-10",
            Path.Combine(_root, "missing.json"), Output, Path.Combine(_root, "cache"),
            false, FakeBulkClient.ForOracleFixture("oracle_tags"), TextWriter.Null, TextWriter.Null, CancellationToken.None));
        Assert.False(Directory.Exists(Output));
    }

    [Theory]
    [InlineData(true, "{")]
    [InlineData(false, "not json")]
    public async Task Run_MalformedInput_Returns2_WritesNothing(bool corruptMap, string malformed)
    {
        using var stderr = new StringWriter();
        Assert.Equal(2, await Run("2026-12-10", mapJson: corruptMap ? malformed : null,
            client: FakeBulkClient.ForOracleFixture("oracle_tags", corruptMap ? null : malformed), stderr: stderr));
        Assert.NotEmpty(stderr.ToString());
        Assert.False(Directory.Exists(Output));
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(ScryfallBulkTypeNotFoundException))]
    public async Task Run_InputFailure_Returns2_WritesNothing(Type exceptionType)
    {
        var exception = (Exception)Activator.CreateInstance(exceptionType, "Input failure.")!;
        using var stderr = new StringWriter();
        Assert.Equal(2, await Run("2026-12-10", client: FakeBulkClient.ForOracleFixture("oracle_tags", downloadError: exception), stderr: stderr));
        Assert.Contains(exception.Message, stderr.ToString());
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public async Task Run_UnexpectedException_Propagates()
    {
        var failure = new InvalidOperationException("Unexpected failure.");
        var client = FakeBulkClient.ForOracleFixture("oracle_tags", downloadError: failure);
        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => Run("2026-12-10", client: client)));
        Assert.False(Directory.Exists(Output));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("oracle_tags.jsonl.gz")]
    [InlineData("oracle_tags.updated_at")]
    public async Task Run_Offline_UsesCacheOnlyAndNamesMissingFile(string? missing)
    {
        var cache = Path.Combine(_root, "cache");
        await ScryfallBulkCache.EnsureAsync(FakeBulkClient.ForOracleFixture("oracle_tags"), "oracle_tags", cache, false);
        if (missing is not null)
            File.Delete(Path.Combine(cache, missing));

        var noNetwork = new FakeBulkClient(new("oracle_tags", "unused", "unused", null)) { FailOnAnyCall = true };
        using var stderr = new StringWriter();
        Assert.Equal(missing is null ? 0 : 2, await Run("2026-12-10", client: noNetwork, stderr: stderr, offline: true));
        if (missing is not null)
            Assert.Contains(missing, stderr.ToString());
        Assert.Equal(missing is null, File.Exists(Path.Combine(Output, "latest.json")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Run_CorruptCachedGzip_Returns2WithRefreshDiagnostic(bool offline)
    {
        const string filename = "oracle_tags.jsonl.gz";
        var cache = Path.Combine(_root, "cache");
        var fixture = FakeBulkClient.ForOracleFixture("oracle_tags");
        await ScryfallBulkCache.EnsureAsync(fixture, "oracle_tags", cache, false);
        File.WriteAllText(Path.Combine(cache, filename), "not a gzip file");

        var client = offline
            ? new FakeBulkClient(new("oracle_tags", "unused", "unused", null)) { FailOnAnyCall = true }
            : fixture;
        using var stderr = new StringWriter();
        Assert.Equal(2, await Run("2026-12-10", client: client, stderr: stderr, offline: offline));
        Assert.Contains(filename, stderr.ToString());
        Assert.Contains("refresh the cache", stderr.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(Path.Combine(Output, "latest.json")));
    }

    [Fact]
    public async Task Run_DownloadFailure_Returns2_WritesNothing()
    {
        using var stderr = new StringWriter();
        var exception = new HttpRequestException("Bulk download failed.");
        Assert.Equal(2, await Run("2026-12-10", client: FakeBulkClient.ForOracleFixture("oracle_tags", downloadError: exception), stderr: stderr));
        Assert.Contains(exception.Message, stderr.ToString());
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public async Task Run_DownloadCanceled_PropagatesCancellation()
    {
        using var stderr = new StringWriter();
        await Assert.ThrowsAsync<OperationCanceledException>(() => Run("2026-12-10",
            client: FakeBulkClient.ForOracleFixture("oracle_tags", downloadError: new OperationCanceledException()), stderr: stderr));
        Assert.Empty(stderr.ToString());
        Assert.False(Directory.Exists(Output));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Run_FilteredMap_ReadsBothBulkTypes(bool offline)
    {
        const string card = """
            {"oracle_id":"92eed395-62ca-4293-882b-8565c40daab5","name":"Test Cycler","keywords":["Cycling"],"oracle_text":"Cycling {2}"}
            """;
        var cards = FakeBulkClient.ForOracleFixture("oracle_cards", card);
        var tags = new FakeBulkClient(
            new("oracle_tags", "2026-12-09T00:00:00Z", "unused", null), "oracle-tags-sample.jsonl")
        {
            AdditionalTypes = new Dictionary<string, FakeBulkClient> { ["oracle_cards"] = cards }
        };
        var client = tags;
        if (offline)
        {
            var cache = Path.Combine(_root, "cache");
            await ScryfallBulkCache.EnsureAsync(tags, "oracle_tags", cache, false);
            await ScryfallBulkCache.EnsureAsync(cards, "oracle_cards", cache, false);
            client = new FakeBulkClient(new("oracle_tags", "unused", "unused", null)) { FailOnAnyCall = true };
        }

        Assert.Equal(0, await Run("2026-12-10", mapJson: FilteredMap(), client: client, offline: offline));
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(Output, "latest.json")));
        Assert.Equal(3, document.RootElement.GetProperty("mapVersion").GetInt32());
        Assert.False(document.RootElement.GetProperty("roles").TryGetProperty(SylvanLibrary, out _));
        Assert.Equal(1, tags.Downloads);
        Assert.Equal(1, cards.Downloads);
        if (offline) Assert.False(client.Called);
    }

    [Theory]
    [InlineData("oracle_cards.jsonl.gz")]
    [InlineData("oracle_cards.updated_at")]
    public async Task Run_FilteredMapOffline_NamesMissingCardsFileAndWritesNothing(string missing)
    {
        var cache = Path.Combine(_root, "cache");
        await ScryfallBulkCache.EnsureAsync(FakeBulkClient.ForOracleFixture("oracle_tags"), "oracle_tags", cache, false);
        await ScryfallBulkCache.EnsureAsync(FakeBulkClient.ForOracleFixture("oracle_cards"), "oracle_cards", cache, false);
        File.Delete(Path.Combine(cache, missing));
        var noNetwork = new FakeBulkClient(new("oracle_tags", "unused", "unused", null)) { FailOnAnyCall = true };
        using var stderr = new StringWriter();

        Assert.Equal(2, await Run("2026-12-10", mapJson: FilteredMap(), client: noNetwork, stderr: stderr, offline: true));
        Assert.Contains(Path.Combine(cache, missing), stderr.ToString());
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public async Task Run_UnfilteredMap_OnlyRequestsTags()
    {
        var tags = FakeBulkClient.ForOracleFixture("oracle_tags");
        Assert.Equal(0, await Run("2026-12-10", client: tags));
        Assert.Equal(1, tags.Downloads);
    }

    private static string FilteredMap() => $$"""
        {
          "version":3,
          "entries":[{"tagId":"{{DrawTag}}","slug":"draw-engine","roleKey":"draw","includeDescendants":false}],
          "denyTagIds":[],
          "roleFilters":[{"roleKey":"draw","filter":"cycling-only-draw","reason":"Only cycling"}]
        }
        """;

    private Task<int> Run(string? generated, string tag = DrawTag, string role = "draw", bool includeWincons = false,
        string? mapJson = null, IScryfallBulkDataClient? client = null, TextWriter? stderr = null, bool offline = false)
    {
        Directory.CreateDirectory(_root);
        var mapPath = Path.Combine(_root, "map.json");
        var entries = new List<object> { new { tagId = tag, slug = "draw-engine", roleKey = role, includeDescendants = false } };
        if (includeWincons)
        {
            entries.Add(new { tagId = "693c1963-6597-4b2f-abe6-42afe3a8da1a", slug = "brainstorm", roleKey = "ramp", includeDescendants = false });
            entries.Add(new { tagId = "67db1fb0-26bd-49a0-9766-84ed4069dbdd", slug = "alternate-win-condition", roleKey = "wincons", includeDescendants = false });
        }
        File.WriteAllText(mapPath, mapJson ?? JsonSerializer.Serialize(new { version = 7, entries, denyTagIds = Array.Empty<string>() }));
        return OracleTagIndexCommandRunner.RunAsync(generated, mapPath, Output, Path.Combine(_root, "cache"),
            false, client ?? FakeBulkClient.ForOracleFixture("oracle_tags"), TextWriter.Null, stderr ?? TextWriter.Null, CancellationToken.None, offline);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
