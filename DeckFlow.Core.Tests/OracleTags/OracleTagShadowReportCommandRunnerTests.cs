using System.IO.Compression;
using System.Text.Json;
using DeckFlow.CLI.ScryfallBulk;
using DeckFlow.CLI;
using DeckFlow.Core.OracleTags;
using DeckFlow.Core.Tests.ScryfallBulk;
using Xunit;

namespace DeckFlow.Core.Tests.OracleTags;

public sealed class OracleTagShadowReportCommandRunnerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private string Index => Path.Combine(_root, "index.json");
    private string Map => Path.Combine(_root, "map.json");
    private string Staples => Path.Combine(_root, "staples.json");
    private string Output => Path.Combine(_root, "out");
    private string Cache => Path.Combine(_root, "cache");
    private static readonly Guid CounterTag = Guid.Parse("dfc20fb1-8980-4343-ab97-53e567677acb");
    private static readonly Guid SecondTag = Guid.Parse("2c531add-3d1d-4ab0-81db-34800f0797c4");
    private const string TagTimestamp = "2026-12-08T00:00:00Z";
    private readonly FakeBulkClient _client = FakeBulkClient.ForOracleFixture("oracle_cards");

    public OracleTagShadowReportCommandRunnerTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Map, JsonSerializer.Serialize(new
        {
            version = 7,
            entries = new[] {
            new { tagId = CounterTag, slug = "counter", roleKey = "interaction-targeted", includeDescendants = false }
        },
            denyTagIds = Array.Empty<string>()
        }));
        File.WriteAllText(Staples, """{"commanders":[{"name":"Test","staples":["counterspell"]}]}""");
        WriteTags();
        WriteIndex();
    }

    private void WriteTags(params Guid[] counterCards) => WriteTagCache((CounterTag, "counter", counterCards));

    private void WriteTagCache(params (Guid Id, string Slug, Guid[] Cards)[] tags)
    {
        Directory.CreateDirectory(Cache);
        File.WriteAllText(Path.Combine(Cache, "oracle_tags.updated_at"), TagTimestamp);
        using var file = File.Create(Path.Combine(Cache, "oracle_tags.jsonl.gz"));
        using var gzip = new GZipStream(file, CompressionMode.Compress);
        using var writer = new StreamWriter(gzip);
        foreach (var (id, slug, cards) in tags)
        {
            writer.WriteLine(JsonSerializer.Serialize(new
            {
                id,
                slug,
                parent_ids = Array.Empty<Guid>(),
                child_ids = Array.Empty<Guid>(),
                taggings = cards.Select(oracleId => new { oracle_id = oracleId, weight = "median" })
            }));
        }
    }

    private void WriteIndex(int format = 1, int version = 7, Dictionary<Guid, IReadOnlyList<string>>? roles = null) =>
        File.WriteAllText(Index, OracleTagRoleIndexJson.Serialize(
            new OracleTagRoleIndex(format, "2026-12-10", TagTimestamp, version, roles ?? new())));

    private Task<int> Run(int examples = 25, TextWriter? stderr = null, bool offline = false,
        IScryfallBulkDataClient? client = null) => OracleTagShadowReportCommandRunner.RunAsync(
        Index, Map, Staples, Output, Cache, false, examples,
        client ?? _client, TextWriter.Null, stderr ?? TextWriter.Null, CancellationToken.None, offline);

    // All ten cards in oracle-cards-sample.jsonl are legal in Commander.
    private const int BaselineCommanderPoolCount = 10;

    [Theory]
    [InlineData(null)]
    [InlineData("not_legal")]
    public async Task Run_OrdinaryCardWithoutLegalCommanderStatus_ExcludesFromCommanderPool(string? status)
    {
        await AssertCommanderPoolAsync("Opt", status, expectedCount: BaselineCommanderPoolCount);
    }

    [Fact]
    public async Task Run_GriselbrandWithUpstreamBan_IncludesInCommanderPool()
    {
        await AssertCommanderPoolAsync("Griselbrand", "banned", expectedCount: BaselineCommanderPoolCount + 1);
    }

    [Theory]
    [InlineData("legal")]
    [InlineData(null)]
    public async Task Run_ManaCryptWithLegalOrMissingStatus_ExcludesFromCommanderPool(string? status)
    {
        await AssertCommanderPoolAsync("Mana Crypt", status, expectedCount: BaselineCommanderPoolCount);
    }

    private async Task AssertCommanderPoolAsync(string? name, string? status, int expectedCount)
    {
        _client.ExtraLine = JsonSerializer.Serialize(new
        {
            name,
            oracle_id = Guid.NewGuid(),
            type_line = "Instant",
            legalities = status is null ? null : new { commander = status }
        });

        Assert.Equal(0, await Run());

        var markdown = File.ReadAllText(Path.Combine(Output, "report.md")).ReplaceLineEndings("\n");
        Assert.Contains($"## Commander-legal\nCards: {expectedCount}\n", markdown);
    }

    [Fact]
    public async Task Run_SampleBulk_WritesMarkdownAndCsv()
    {
        Assert.Equal(0, await Run());
        var markdown = File.ReadAllText(Path.Combine(Output, "report.md"));
        var csv = File.ReadAllText(Path.Combine(Output, "disagreements.csv"));
        Assert.Contains(OracleTagShadowReportCommandRunner.Limitation, markdown);
        Assert.Contains("2026-12-09T00:00:00Z", markdown);
        Assert.Contains("Map version: 7", markdown);
        Assert.Contains("## Commander-legal", markdown);
        Assert.Contains("## cEDH staples", markdown);
        Assert.Contains("Cards: 1\n", markdown);
        Assert.Contains("no mapped tag roles", markdown);
        Assert.DoesNotContain("untagged", markdown);
        Assert.DoesNotContain("\r", markdown);
        Assert.DoesNotContain("\r", csv);
        Assert.StartsWith("slice,role,bucket,oracle_id,name,edhrec_rank,tag_sources\n", csv);
        Assert.Contains(",Counterspell,16", csv);
        Assert.Contains("cEDH staples,interaction-targeted,hand-only", csv);
    }

    [Fact]
    public async Task Run_ExamplesCap_OnlyLimitsMarkdownNotCsv()
    {
        var handId = Guid.NewGuid();
        var firstTagId = Guid.NewGuid();
        var secondTagId = Guid.NewGuid();
        string Line(Guid id, string name, string text, int rank) => JsonSerializer.Serialize(new
        {
            name,
            oracle_id = id,
            type_line = "Instant",
            oracle_text = text,
            edhrec_rank = rank,
            legalities = new { commander = "legal" }
        });
        _client.ExtraLine = string.Join('\n',
            Line(handId, "Extra Counter", "Counter target spell.", 1000),
            Line(firstTagId, "First Tag", "Draw two cards.", 1),
            Line(secondTagId, "Second Tag", "Draw two cards.", 2));
        WriteTags(firstTagId, secondTagId);
        WriteIndex(roles: new()
        {
            [firstTagId] = ["interaction-targeted"],
            [secondTagId] = ["interaction-targeted"]
        });
        File.WriteAllText(Staples, """{"commanders":[{"name":"Test","staples":["Counterspell","Extra Counter","First Tag","Second Tag"]}]}""");

        Assert.Equal(0, await Run());
        var fullCsv = File.ReadAllText(Path.Combine(Output, "disagreements.csv"));
        foreach (var slice in new[] { "Commander-legal", "cEDH staples" })
        {
            Assert.Contains($"{slice},interaction-targeted,hand-only,{handId},Extra Counter,1000", fullCsv);
            Assert.Contains($"{slice},interaction-targeted,tag-only,{firstTagId},First Tag,1", fullCsv);
            Assert.Contains($"{slice},interaction-targeted,tag-only,{secondTagId},Second Tag,2", fullCsv);
        }

        Assert.Equal(0, await Run(examples: 1));
        Assert.Equal(fullCsv, File.ReadAllText(Path.Combine(Output, "disagreements.csv")));
        var markdown = File.ReadAllText(Path.Combine(Output, "report.md"));
        Assert.Contains("- First Tag (", markdown);
        Assert.DoesNotContain("- Second Tag (", markdown);
        Assert.DoesNotContain("- Extra Counter (", markdown);

        Assert.Equal(0, await Run(examples: 0));
        Assert.Equal(fullCsv, File.ReadAllText(Path.Combine(Output, "disagreements.csv")));
        Assert.DoesNotContain("- First Tag (", File.ReadAllText(Path.Combine(Output, "report.md")));
    }

    [Fact]
    public async Task Run_AttributionAndLabelSample_CoverBothSlicesAndAllBuckets()
    {
        const string role = "interaction-targeted";
        var firstTagOnly = Guid.NewGuid();
        var secondTagOnly = Guid.NewGuid();
        var firstHandOnly = Guid.NewGuid();
        var secondHandOnly = Guid.NewGuid();
        var bothAlpha = Guid.NewGuid();
        var bothBeta = Guid.NewGuid();
        var bothUnranked = Guid.NewGuid();
        var commanderOnly = Guid.NewGuid();
        var overridden = Guid.NewGuid();
        const string counter = "Counter target spell.";
        const string draw = "Draw two cards.";

        string Card(Guid id, string name, string text, int? rank) => JsonSerializer.Serialize(new
        {
            name,
            oracle_id = id,
            type_line = "Instant",
            oracle_text = text,
            edhrec_rank = rank,
            legalities = new { commander = "legal" }
        });
        var faceCard = JsonSerializer.Serialize(new
        {
            name = "=Override",
            oracle_id = overridden,
            edhrec_rank = 1,
            legalities = new { commander = "legal" },
            card_faces = new[]
            {
                new { type_line = "Instant", oracle_text = "=Draw two cards." },
                new { type_line = "Sorcery", oracle_text = "Draw a card." }
            }
        });
        var client = FakeBulkClient.ForOracleFixture("oracle_cards", string.Join('\n',
            Card(secondTagOnly, "Second Tag", draw, 12),
            Card(firstTagOnly, "First Tag", draw, 2),
            Card(secondHandOnly, "Second Hand", counter, null),
            Card(firstHandOnly, "First Hand", counter, 3),
            Card(bothUnranked, "Both Unranked", counter, null),
            Card(bothBeta, "Both Beta", counter, 7),
            Card(bothAlpha, "Both Alpha", counter, 7),
            Card(commanderOnly, "Commander Only", counter, 1),
            faceCard));
        WriteTagCache(
            (CounterTag, "counter", [firstTagOnly, secondTagOnly, bothAlpha, bothBeta, bothUnranked, commanderOnly]),
            (SecondTag, "another-counter", [firstTagOnly, bothAlpha, commanderOnly]));
        File.WriteAllText(Map, JsonSerializer.Serialize(new
        {
            version = 7,
            denyTagIds = Array.Empty<Guid>(),
            entries = new[] { CounterTag, SecondTag }.Select(tagId => new
            {
                tagId,
                slug = "informational",
                roleKey = role,
                includeDescendants = false
            }),
            roleOverrides = new[]
            {
                new { oracleId = overridden, name = "=Override", add = new[] { "ramp" }, remove = Array.Empty<string>(), reason = "Fixture" }
            }
        }));
        WriteIndex(roles: new()
        {
            [firstTagOnly] = [role],
            [secondTagOnly] = [role],
            [bothAlpha] = [role],
            [bothBeta] = [role],
            [bothUnranked] = [role],
            [commanderOnly] = [role],
            [overridden] = ["ramp"]
        });
        File.WriteAllText(Staples, """
            {"commanders":[{"staples":["First Tag","Second Tag","First Hand","Second Hand","Both Alpha","Both Beta","Both Unranked","=Override"]}]}
            """);

        Assert.Equal(0, await Run(examples: 0, client: client));
        var sections = File.ReadAllText(Path.Combine(Output, "report.md")).Split("## cEDH staples", StringSplitOptions.None);
        Assert.Equal(2, sections.Length);
        Assert.Contains($"| interaction-targeted | counter | {CounterTag:D} | 4 | 2 |", sections[0]);
        Assert.Contains($"| interaction-targeted | another-counter | {SecondTag:D} | 2 | 1 |", sections[0]);
        Assert.Contains($"| interaction-targeted | counter | {CounterTag:D} | 3 | 2 |", sections[1]);
        Assert.Contains($"| interaction-targeted | another-counter | {SecondTag:D} | 1 | 1 |", sections[1]);
        Assert.All(sections, section =>
        {
            Assert.Contains("| role | tag slug | tag id | both | tag-only |", section);
            Assert.Contains("| ramp | override |  | 0 | 1 |", section);
            Assert.Contains("| ramp | 0 | 0 | 1 | 0.00% |", section);
        });

        var disagreements = File.ReadAllLines(Path.Combine(Output, "disagreements.csv")).Skip(1).ToArray();
        Assert.Equal(10, disagreements.Length);
        Assert.Equal(2, disagreements.Count(row => row.Contains($"{firstTagOnly},First Tag,2,another-counter;counter")));
        Assert.Equal(2, disagreements.Count(row => row.Contains($"ramp,tag-only,{overridden},'=Override,1,override")));

        var sample = File.ReadAllText(Path.Combine(Output, "label-sample.csv"));
        Assert.StartsWith("role,bucket,oracle_id,name,edhrec_rank,tag_sources,type_line,oracle_text,label,reason\n", sample);
        var sampledIds = sample.Split('\n').Where(row => row.StartsWith(role, StringComparison.Ordinal))
            .Select(row => Guid.Parse(row.Split(',')[2]));
        Assert.Equal(new[] { firstTagOnly, secondTagOnly, firstHandOnly, secondHandOnly, bothAlpha, bothBeta, bothUnranked }, sampledIds);
        Assert.Contains($"ramp,tag-only,{overridden},'=Override,1,override,\"Instant\n//\nSorcery\",\"'=Draw two cards.\n//\nDraw a card.\",,\n", sample);
        Assert.All(sample.Split('\n').Where(row => row.StartsWith(role, StringComparison.Ordinal)),
            row => Assert.EndsWith(",,", row));
    }

    [Fact]
    public async Task Report_Header_StatesPoolPassesExcluded()
    {
        Assert.Equal(0, await Run());
        Assert.Contains("Hand roles are single-card CutLabRoleAssigner.AssignRoles output in cEDH mode; pool-aware passes (CutLabEnablersPass, CutLabTokenRampPass, CutLabComboWinconPass) and crowd categories are excluded.",
            File.ReadAllText(Path.Combine(Output, "report.md")));
    }

    [Fact]
    public async Task Run_QuotedCardName_WritesRfc4180Fields()
    {
        const string name = "Odd, \"Card\"\nName";
        _client.ExtraLine = JsonSerializer.Serialize(new
        {
            name,
            oracle_id = Guid.NewGuid(),
            type_line = "Instant",
            oracle_text = "Counter target spell.",
            legalities = new { commander = "legal" }
        });
        Assert.Equal(0, await Run());
        Assert.Contains("\"Odd, \"\"Card\"\"\nName\"", File.ReadAllText(Path.Combine(Output, "disagreements.csv")));
    }

    [Theory]
    [InlineData("+2 Mace", "'+2 Mace")]
    [InlineData("=SUM(1)", "'=SUM(1)")]
    [InlineData("-Card", "'-Card")]
    [InlineData("@Card", "'@Card")]
    [InlineData("\tCard", "'\tCard")]
    [InlineData("\rCard", "\"'\rCard\"")]
    [InlineData("+Odd, Card", "\"'+Odd, Card\"")]
    public async Task Run_FormulaLeadingCardName_GuardsCsvOnly(string name, string csvField)
    {
        var id = Guid.NewGuid();
        _client.ExtraLine = JsonSerializer.Serialize(new
        {
            name,
            oracle_id = id,
            type_line = "Instant",
            oracle_text = "Counter target spell.",
            edhrec_rank = 1000,
            legalities = new { commander = "legal" }
        });

        Assert.Equal(0, await Run());
        Assert.Contains($"Commander-legal,interaction-targeted,hand-only,{id},{csvField},1000,\n",
            File.ReadAllText(Path.Combine(Output, "disagreements.csv")));
        Assert.Contains($"- {name.Replace('\r', ' ')} ({id}; EDHREC rank: 1000)",
            File.ReadAllText(Path.Combine(Output, "report.md")));
    }

    [Fact]
    public async Task Run_StapleMembership_IsCaseInsensitive_AndIndependentOfLegality()
    {
        const string name = "Banned Staple";
        File.WriteAllText(Staples, JsonSerializer.Serialize(new
        {
            commanders = new[] { new { name = "Test", staples = new[] { name.ToUpperInvariant() } } }
        }));
        _client.ExtraLine = JsonSerializer.Serialize(new
        {
            name,
            oracle_id = Guid.NewGuid(),
            type_line = "Instant",
            oracle_text = "Counter target spell.",
            legalities = new { commander = "banned" }
        });
        Assert.Equal(0, await Run());
        var csv = File.ReadAllText(Path.Combine(Output, "disagreements.csv"));
        Assert.Contains($"cEDH staples,interaction-targeted,hand-only,", csv);
        var rows = csv.Split('\n').Where(row => row.Contains(name, StringComparison.Ordinal)).ToArray();
        Assert.StartsWith("cEDH staples,", Assert.Single(rows));
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("{}")]
    public async Task Run_InvalidBulk_Returns2_WritesNothing(string line)
    {
        _client.ExtraLine = line;
        using var stderr = new StringWriter();
        Assert.Equal(2, await Run(stderr: stderr));
        Assert.Contains("Malformed oracle_cards JSONL", stderr.ToString());
        Assert.False(Directory.Exists(Output));
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("{}")]
    [InlineData("{\"commanders\":[{}]}")]
    public async Task Run_InvalidStaples_Returns2WithContext(string json)
    {
        File.WriteAllText(Staples, json);
        using var stderr = new StringWriter();
        Assert.Equal(2, await Run(stderr: stderr));
        Assert.Contains($"Malformed staples JSON in {Staples}", stderr.ToString());
        Assert.False(_client.Called);
        Assert.False(Directory.Exists(Output));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("oracle_cards.jsonl.gz")]
    [InlineData("oracle_cards.updated_at")]
    public async Task Run_Offline_UsesCacheOnlyAndNamesMissingFile(string? missing)
    {
        await ScryfallBulkCache.EnsureAsync(_client, "oracle_cards", Cache, false);
        if (missing is not null)
            File.Delete(Path.Combine(Cache, missing));

        var noNetwork = new FakeBulkClient(new("oracle_cards", "unused", "unused", null)) { FailOnAnyCall = true };
        using var stderr = new StringWriter();
        Assert.Equal(missing is null ? 0 : 2, await Run(stderr: stderr, offline: true, client: noNetwork));
        if (missing is not null)
            Assert.Contains(missing, stderr.ToString());
        Assert.Equal(missing is null, Directory.Exists(Output));
    }

    [Theory]
    [InlineData("oracle_tags.jsonl.gz", false)]
    [InlineData("oracle_tags.jsonl.gz", true)]
    [InlineData("oracle_cards.jsonl.gz", false)]
    [InlineData("oracle_cards.jsonl.gz", true)]
    public async Task Run_CorruptCachedGzip_Returns2WithRefreshDiagnostic(string filename, bool offline)
    {
        await ScryfallBulkCache.EnsureAsync(_client, "oracle_cards", Cache, false);
        File.WriteAllText(Path.Combine(Cache, filename), "not a gzip file");

        var client = offline
            ? new FakeBulkClient(new("oracle_cards", "unused", "unused", null)) { FailOnAnyCall = true }
            : _client;
        using var stderr = new StringWriter();
        Assert.Equal(2, await Run(stderr: stderr, offline: offline, client: client));
        Assert.Contains(filename, stderr.ToString());
        Assert.Contains("refresh the cache", stderr.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(Output));
    }

    [Theory]
    [InlineData("timestamp")]
    [InlineData("oracle_tags.jsonl.gz")]
    [InlineData("oracle_tags.updated_at")]
    [InlineData("map")]
    [InlineData("roles")]
    public async Task Run_StaleIndex_Returns2WithRebuildDiagnostic(string mismatch)
    {
        switch (mismatch)
        {
            case "timestamp":
                File.WriteAllText(Path.Combine(Cache, "oracle_tags.updated_at"), "different");
                break;
            case "map":
                WriteIndex(version: 8);
                break;
            case "roles":
                var mismatchedCard = Guid.NewGuid();
                WriteTags(mismatchedCard);
                WriteIndex(roles: new() { [mismatchedCard] = ["draw"] });
                break;
            default:
                File.Delete(Path.Combine(Cache, mismatch));
                break;
        }

        using var stderr = new StringWriter();
        Assert.Equal(2, await Run(stderr: stderr));
        Assert.Contains("Rebuild the index", stderr.ToString());
        Assert.False(_client.Called);
        Assert.Equal(0, _client.Downloads);
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public async Task Run_DefaultMap_UsesMapBesideIndex()
    {
        File.Move(Map, Path.Combine(_root, "tag-role-map.json"));
        Assert.Equal(0, await OracleTagShadowReportCommandRunner.RunAsync(Index, null, Staples, Output,
            Path.Combine(_root, "cache"), false, 0, _client, TextWriter.Null, TextWriter.Null, CancellationToken.None));
        Assert.StartsWith("slice,role,bucket,oracle_id,name,edhrec_rank,tag_sources\n", File.ReadAllText(Path.Combine(Output, "disagreements.csv")));
    }

    [Fact]
    public async Task Run_DownloadFailure_Returns2_WritesNothing()
    {
        using var stderr = new StringWriter();
        _client.DownloadError = new HttpRequestException("Bulk download failed.");
        Assert.Equal(2, await Run(stderr: stderr));
        Assert.Contains(_client.DownloadError.Message, stderr.ToString());
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public async Task Run_DownloadCanceled_PropagatesCancellation()
    {
        using var stderr = new StringWriter();
        _client.DownloadError = new OperationCanceledException();
        await Assert.ThrowsAsync<OperationCanceledException>(() => Run(stderr: stderr));
        Assert.Empty(stderr.ToString());
        Assert.False(Directory.Exists(Output));
    }

    [Theory]
    [InlineData("version", "Index map version")]
    [InlineData("timestamp", "Cached oracle_tags updated_at differs")]
    [InlineData("cards", "oracle_cards.jsonl.gz")]
    [InlineData("sidecar", "oracle_cards.updated_at")]
    [InlineData("corrupt", "Invalid gzip payload")]
    [InlineData("roles", "Recomputed oracle tag roles differ")]
    [InlineData("staples", "Malformed staples JSON")]
    public async Task Run_FilteredMap_UsesRequiredFailureOrder(string failure, string expected)
    {
        WriteFilteredMap();
        WriteIndex(version: failure == "version" ? 2 : 3);
        File.WriteAllText(Staples, "{");
        if (failure == "timestamp")
            File.WriteAllText(Path.Combine(Cache, "oracle_tags.updated_at"), "different");

        if (failure is "sidecar" or "corrupt" or "roles" or "staples")
        {
            await ScryfallBulkCache.EnsureAsync(_client, "oracle_cards", Cache, false);
            if (failure == "sidecar") File.Delete(Path.Combine(Cache, "oracle_cards.updated_at"));
            if (failure == "corrupt") File.WriteAllText(Path.Combine(Cache, "oracle_cards.jsonl.gz"), "invalid gzip");
            if (failure == "roles") WriteTags(Guid.NewGuid());
        }

        var noNetwork = new FakeBulkClient(new("oracle_cards", "unused", "unused", null)) { FailOnAnyCall = true };
        using var stderr = new StringWriter();
        Assert.Equal(2, await Run(stderr: stderr, offline: true, client: noNetwork));
        Assert.Contains(expected, stderr.ToString());
        if (failure is "cards" or "sidecar" or "corrupt")
            Assert.Contains(Path.Combine(Cache, "oracle_cards"), stderr.ToString());
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public async Task Run_FilteredMap_RecomputesV3AndCountsAllRemovedCardRoles()
    {
        var legal = Guid.NewGuid();
        var notLegal = Guid.NewGuid();
        var keepsDraw = Guid.NewGuid();
        var missing = Guid.NewGuid();
        WriteFilteredMap();
        WriteTags(legal, notLegal, keepsDraw, missing);
        WriteIndex(version: 3, roles: new() { [keepsDraw] = ["draw"], [missing] = ["draw"] });
        var cards = FakeBulkClient.ForOracleFixture("oracle_cards", string.Join('\n',
            Card(legal, "Legal Cycler", "legal", "Cycling {2}"),
            Card(notLegal, "Non-Staple Cycler", "not_legal", "Cycling {2}"),
            Card(keepsDraw, "Separate Draw", "legal", "Cycling {2}\nDraw a card.")));
        await ScryfallBulkCache.EnsureAsync(cards, "oracle_cards", Cache, false);
        var noNetwork = new FakeBulkClient(new("oracle_cards", "unused", "unused", null)) { FailOnAnyCall = true };
        using var stderr = new StringWriter();

        Assert.Equal(0, await Run(stderr: stderr, offline: true, client: noNetwork));
        var markdown = File.ReadAllText(Path.Combine(Output, "report.md"));
        Assert.Contains("Map version: 3", markdown);
        Assert.Contains("| cycling-only-draw | 2 | 1 |", markdown);
        Assert.Contains("Cards missing facts for at least one filter-eligible role: 1", markdown);

        static string Card(Guid id, string name, string legality, string text) => JsonSerializer.Serialize(new
        {
            oracle_id = id,
            name,
            type_line = "Sorcery",
            oracle_text = text,
            keywords = new[] { "Cycling" },
            legalities = new { commander = legality }
        });
    }

    private void WriteFilteredMap() => File.WriteAllText(Map, $$"""
        {
          "version":3,
          "entries":[{"tagId":"{{CounterTag}}","slug":"counter","roleKey":"draw","includeDescendants":false}],
          "denyTagIds":[],
          "roleFilters":[{"roleKey":"draw","filter":"cycling-only-draw","reason":"Only cycling"}]
        }
        """);

    private async Task AssertClosed()
    {
        Assert.Equal(2, await Run());
        Assert.False(Directory.Exists(Output));
        Assert.False(_client.Called);
    }

    [Fact]
    public async Task Run_IndexMissing_Returns2_WritesNothing()
    {
        File.Delete(Index);
        await AssertClosed();
    }

    [Fact]
    public async Task Run_IndexCorrupt_Returns2_WritesNothing()
    {
        File.WriteAllText(Index, "{broken");
        await AssertClosed();
    }

    [Fact]
    public async Task Run_IndexIncompatibleVersion_Returns2_WritesNothing()
    {
        WriteIndex(format: 999);
        await AssertClosed();
    }

    [Fact]
    public async Task Run_MapVersionMismatch_Returns2_WritesNothing()
    {
        WriteIndex(version: 8);
        await AssertClosed();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-25)]
    public async Task Run_BadExamples_Returns1(int examples)
    {
        Assert.Equal(1, await Run(examples));
        Assert.False(Directory.Exists(Output));
        Assert.False(_client.Called);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
