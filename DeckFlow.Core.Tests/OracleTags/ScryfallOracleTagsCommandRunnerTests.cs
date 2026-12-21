using DeckFlow.CLI;
using DeckFlow.CLI.ScryfallBulk;
using DeckFlow.Core.OracleTags;
using DeckFlow.Core.Tests.ScryfallBulk;
using Xunit;

namespace DeckFlow.Core.Tests.OracleTags;

public sealed class ScryfallOracleTagsCommandRunnerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Run_UsesBothOfflineCachesAndIndexesAllFaceIds()
    {
        const string oracleTags = """
            {"id":"0e87cf9c-591e-4f2a-b4fd-675021f120ae","slug":"old-slug","label":"spot-removal","parent_ids":null,"child_ids":null,"taggings":[{"oracle_id":"92eed395-62ca-4293-882b-8565c40daab5","weight":"1"}]}
            {"id":"97dc6a1e-f6d5-46b6-afee-df9cd1c865c1","slug":"renamed-meme","label":"Meme","parent_ids":null,"child_ids":null,"taggings":[]}
            {"id":"795fa942-c924-4a69-bae6-5b4e9635c7d1","slug":"draw","parent_ids":[],"child_ids":[],"taggings":[{"oracle_id":"073949d1-9108-4a88-b3ed-9218a6ef304a","weight":"1"},{"oracle_id":"fc4d69f3-0ae1-410a-8346-47c44dc8beb6","weight":"1"}]}
            """;
        const string oracleCards = """
            {"name":"Front // Back","card_faces":[{"oracle_id":"92eed395-62ca-4293-882b-8565c40daab5"},{"oracle_id":"073949d1-9108-4a88-b3ed-9218a6ef304a"}]}
            {"name":"Single Face","oracle_id":"fc4d69f3-0ae1-410a-8346-47c44dc8beb6"}
            """;
        var cache = Path.Combine(_root, "cache");
        var output = Path.Combine(_root, "out");
        await ScryfallBulkCache.EnsureAsync(FakeBulkClient.ForOracleFixture("oracle_tags", oracleTags),
            "oracle_tags", cache, false);
        await ScryfallBulkCache.EnsureAsync(FakeBulkClient.ForOracleFixture("oracle_cards", oracleCards),
            "oracle_cards", cache, false);
        var noNetwork = new FakeBulkClient(new("oracle_tags", "unused", "unused", null)) { FailOnAnyCall = true };
        using var stdout = new StringWriter();

        Assert.Equal(0, await ScryfallOracleTagsCommandRunner.RunAsync(output, cache, false, true,
            noNetwork, stdout, TextWriter.Null, CancellationToken.None));

        Assert.False(noNetwork.Called);
        Assert.Contains("Cards: 2. Tags kept: 2. Tags dropped as noise: 1.", stdout.ToString());
        Assert.Equal(OracleTagCardIndexLoadStatus.Ok, OracleTagCardIndexJson.Load(Path.Combine(output, "latest.json"), out var index));
        Assert.NotNull(index);
        Assert.Equal(new[] { "Draw", "Spot Removal" }, index.Lookup("back"));
        Assert.Equal(new[] { "Draw" }, index.Lookup("Single Face"));
    }

    [Fact]
    public async Task Run_MissingOfflineCardsCachePreservesExistingSnapshot()
    {
        var cache = Path.Combine(_root, "cache");
        var output = Path.Combine(_root, "out");
        Directory.CreateDirectory(output);
        var latest = Path.Combine(output, "latest.json");
        await File.WriteAllTextAsync(latest, "existing snapshot");
        await ScryfallBulkCache.EnsureAsync(FakeBulkClient.ForOracleFixture("oracle_tags"), "oracle_tags", cache, false);
        var noNetwork = new FakeBulkClient(new("oracle_tags", "unused", "unused", null)) { FailOnAnyCall = true };
        using var stderr = new StringWriter();

        Assert.Equal(2, await ScryfallOracleTagsCommandRunner.RunAsync(output, cache, false, true,
            noNetwork, TextWriter.Null, stderr, CancellationToken.None));

        Assert.False(noNetwork.Called);
        Assert.Contains("oracle_cards.jsonl.gz", stderr.ToString());
        Assert.Equal("existing snapshot", await File.ReadAllTextAsync(latest));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
