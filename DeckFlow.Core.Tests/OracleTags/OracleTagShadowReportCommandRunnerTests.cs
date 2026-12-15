using System.Text.Json;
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
    private readonly FakeBulkClient _client = FakeBulkClient.ForOracleFixture("oracle_cards");

    public OracleTagShadowReportCommandRunnerTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Map, JsonSerializer.Serialize(new
        {
            version = 7,
            entries = new[] {
            new { tagId = Guid.NewGuid(), slug = "counter", roleKey = "interaction-targeted", includeDescendants = false }
        },
            denyTagIds = Array.Empty<string>()
        }));
        File.WriteAllText(Staples, """{"commanders":[{"name":"Test","staples":["counterspell"]}]}""");
        WriteIndex();
    }

    private void WriteIndex(int format = 1, int version = 7) => File.WriteAllText(Index,
        OracleTagRoleIndexJson.Serialize(new OracleTagRoleIndex(format, "2026-12-10", "source", version,
            new Dictionary<Guid, IReadOnlyList<string>>())));

    private Task<int> Run(int examples = 25, TextWriter? stderr = null) => OracleTagShadowReportCommandRunner.RunAsync(
        Index, Map, Staples, Output, Path.Combine(_root, "cache"), false, examples,
        _client, TextWriter.Null, stderr ?? TextWriter.Null, CancellationToken.None);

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

    [Theory]
    [InlineData(null, null, 0)]
    [InlineData("", null, 0)]
    [InlineData(null, "legal", 1)]
    [InlineData("", "legal", 1)]
    public async Task Run_MissingOrEmptyCardName_PreservesUpstreamCommanderStatus(
        string? name, string? status, int extraCommanderCards)
    {
        await AssertCommanderPoolAsync(name, status, BaselineCommanderPoolCount + extraCommanderCards);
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
        Assert.StartsWith("slice,role,bucket,oracle_id,name,edhrec_rank\n", csv);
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
        File.WriteAllText(Index, OracleTagRoleIndexJson.Serialize(new OracleTagRoleIndex(1, "2026-12-10", "source", 7,
            new Dictionary<Guid, IReadOnlyList<string>>
            {
                [firstTagId] = ["interaction-targeted"],
                [secondTagId] = ["interaction-targeted"]
            })));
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
        Assert.Contains($"Commander-legal,interaction-targeted,hand-only,{id},{csvField},1000\n",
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

    [Fact]
    public async Task Run_InvalidBulk_Returns2_WritesNothing()
    {
        _client.ExtraLine = "{broken";
        Assert.Equal(2, await Run());
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public async Task Run_DefaultMap_UsesMapBesideIndex()
    {
        File.Move(Map, Path.Combine(_root, "tag-role-map.json"));
        Assert.Equal(0, await OracleTagShadowReportCommandRunner.RunAsync(Index, null, Staples, Output,
            Path.Combine(_root, "cache"), false, 0, _client, TextWriter.Null, TextWriter.Null, CancellationToken.None));
        Assert.StartsWith("slice,role,bucket,oracle_id,name,edhrec_rank\n", File.ReadAllText(Path.Combine(Output, "disagreements.csv")));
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
