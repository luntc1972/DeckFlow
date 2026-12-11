using System.IO.Compression;
using System.Text.Json;
using DeckFlow.CLI;
using DeckFlow.CLI.ScryfallBulk;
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
            false, new FakeBulkClient(), TextWriter.Null, TextWriter.Null, CancellationToken.None));
        Assert.False(Directory.Exists(Output));
    }

    [Theory]
    [InlineData(true, "{")]
    [InlineData(false, "not json")]
    public async Task Run_MalformedInput_Returns2_WritesNothing(bool corruptMap, string malformed)
    {
        using var stderr = new StringWriter();
        Assert.Equal(2, await Run("2026-12-10", mapJson: corruptMap ? malformed : null,
            client: new FakeBulkClient(corruptMap ? null : malformed), stderr: stderr));
        Assert.NotEmpty(stderr.ToString());
        Assert.False(Directory.Exists(Output));
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task Run_InputFailure_Returns2_WritesNothing(Type exceptionType)
    {
        var exception = (Exception)Activator.CreateInstance(exceptionType, "Input failure.")!;
        using var stderr = new StringWriter();
        Assert.Equal(2, await Run("2026-12-10", client: new FakeBulkClient(downloadError: exception), stderr: stderr));
        Assert.Contains(exception.Message, stderr.ToString());
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public async Task Run_DownloadFailure_Returns2_WritesNothing()
    {
        using var stderr = new StringWriter();
        var exception = new HttpRequestException("Bulk download failed.");
        Assert.Equal(2, await Run("2026-12-10", client: new FakeBulkClient(downloadError: exception), stderr: stderr));
        Assert.Contains(exception.Message, stderr.ToString());
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public async Task Run_DownloadCanceled_PropagatesCancellation()
    {
        using var stderr = new StringWriter();
        await Assert.ThrowsAsync<OperationCanceledException>(() => Run("2026-12-10",
            client: new FakeBulkClient(downloadError: new OperationCanceledException()), stderr: stderr));
        Assert.Empty(stderr.ToString());
        Assert.False(Directory.Exists(Output));
    }

    private Task<int> Run(string? generated, string tag = DrawTag, string role = "draw", bool includeWincons = false,
        string? mapJson = null, IScryfallBulkDataClient? client = null, TextWriter? stderr = null)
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
            false, client ?? new FakeBulkClient(), TextWriter.Null, stderr ?? TextWriter.Null, CancellationToken.None);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private sealed class FakeBulkClient(string? bulkContent = null, Exception? downloadError = null) : IScryfallBulkDataClient
    {
        public Task<ScryfallBulkEntry> GetEntryAsync(string type, CancellationToken cancellationToken = default)
        {
            Assert.Equal("oracle_tags", type);
            return Task.FromResult(new ScryfallBulkEntry(type, "2026-12-09T00:00:00Z", "unused", null));
        }

        public async Task DownloadAsync(ScryfallBulkEntry entry, string targetPath, CancellationToken cancellationToken = default)
        {
            if (downloadError != null)
                throw downloadError;
            await using var fixture = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "OracleTags", "oracle-tags-sample.jsonl"));
            await using var target = File.Create(targetPath);
            await using var gzip = new GZipStream(target, CompressionMode.Compress);
            if (bulkContent != null)
            {
                await gzip.WriteAsync(System.Text.Encoding.UTF8.GetBytes(bulkContent), cancellationToken);
                return;
            }
            await fixture.CopyToAsync(gzip, cancellationToken);
        }
    }
}
