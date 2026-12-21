using System.Text.Json;
using DeckFlow.Core.Commander;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Models;
using DeckFlow.Web.Models;
using Xunit;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class CutLabToolTests
{
    [Theory]
    [InlineData("-", DeckInputSource.PasteText)]
    [InlineData("https://moxfield.com/decks/example", DeckInputSource.PublicUrl)]
    public async Task CutLab_FreshRequest_NoStateOrCardAction(string deck, DeckInputSource source)
    {
        using var fixture = new CutLabFixture();
        Assert.Equal(0, await fixture.InvokeAsync($"--deck {deck} --primary-plan combo --secondary-plan control --bracket 3 --play-experience interactive --commander Atraxa --include-sideboard --include-maybeboard"));
        var options = Assert.IsType<CutLabAnalysisOptions>(fixture.Options);
        Assert.Equal(source == DeckInputSource.PublicUrl ? deck : "1 Sol Ring", fixture.DeckSource);
        Assert.Equal("combo", options.PrimaryPlan);
        Assert.Equal("control", options.SecondaryPlan);
        Assert.Equal(3, options.Bracket);
        Assert.Equal("interactive", options.PlayExperience);
        Assert.Equal("Atraxa", options.SelectedCommander);
        Assert.True(options.IncludeSideboard);
        Assert.True(options.IncludeMaybeboard);
        Assert.Empty(options.PlanStrategies);
        Assert.Empty(options.PlanThemes);
        Assert.Null(options.PlanArchetype);
        Assert.Null(options.PriorState);
        Assert.Null(fixture.PriorStateJson);
    }

    [Fact]
    public async Task CutLab_MapsFindingsRoundPlanDeltas()
    {
        using var fixture = new CutLabFixture
        {
            Result = new CutLabRunResult
            {
                DeckName = "Example",
                Warnings = ["import warning"],
                Analysis = new CutLabAnalysisResult
                {
                    Facts = new CutLabAnalysisFacts
                    {
                        HasResult = true,
                        CardCount = 104,
                        IsLegal = false,
                        BoardCounts = new BoardCounts { MainboardCount = 100, SideboardCount = 3, MaybeboardCount = 1 },
                        BannedCardsPresent = ["Black Lotus"],
                        RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>> { ["Sol Ring"] = ["ramp"] },
                        ResolvedFloors = [new CutLabResolvedFloor { Role = "ramp", Floor = 10 }],
                        Findings = new CutLabStructuralFindingsResult(
                            [new CutLabFinding(CutLabFindingKind.CurveCongestion, "Crowded curve", "Trim expensive cards",
                                [new CutLabFindingEvidence("Sol Ring", 1)])], true, true),
                        InitialProposalDeltas = new CutLabProposalDeltas { CardName = "Sol Ring", ChangedFamilyCount = 2 },
                    },
                    RoundPlan = new CutLabRoundPlan { Queue = [], CardsRemainingToTarget = 4 },
                },
            },
        };
        Assert.Equal(0, await fixture.InvokeAsync("--deck -"));
        using var json = fixture.Json();
        var data = json.RootElement.GetProperty("data");
        var ruleset = CommanderRuleset.LoadEmbedded();
        Assert.Equal(ruleset.RulesetId, data.GetProperty("commanderRulesetId").GetString());
        Assert.Equal(ruleset.EffectiveDate, data.GetProperty("commanderRulesetDate").Deserialize<DateOnly>());
        Assert.Equal("Example", data.GetProperty("deckName").GetString());
        Assert.Equal(104, data.GetProperty("cardCount").GetInt32());
        Assert.False(data.GetProperty("isLegal").GetBoolean());
        Assert.Equal("Black Lotus", data.GetProperty("bannedCardsPresent")[0].GetString());
        Assert.Equal(3, data.GetProperty("boardCounts").GetProperty("sideboardCount").GetInt32());
        Assert.Equal("ramp", data.GetProperty("roleAssignmentsByCardName").GetProperty("Sol Ring")[0].GetString());
        Assert.Equal(10, data.GetProperty("resolvedFloors")[0].GetProperty("floor").GetInt32());
        Assert.True(data.GetProperty("findings").GetProperty("comboDataAvailable").GetBoolean());
        Assert.Equal("Crowded curve", data.GetProperty("findings").GetProperty("findings")[0].GetProperty("heading").GetString());
        Assert.Equal(4, data.GetProperty("roundPlan").GetProperty("cardsRemainingToTarget").GetInt32());
        Assert.Equal("Sol Ring", data.GetProperty("initialProposalDeltas").GetProperty("cardName").GetString());
        Assert.Equal("import warning", json.RootElement.GetProperty("warnings")[0].GetString());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("packet").ValueKind);
    }

    [Fact]
    public async Task CutLab_ExcludedMembersAbsentFromJson()
    {
        using var fixture = new CutLabFixture { Result = new CutLabRunResult { Analysis = new CutLabAnalysisResult(), SerializedStateJson = "private state" } };
        Assert.Equal(0, await fixture.InvokeAsync("--deck -"));
        using var json = fixture.Json();
        AssertExcluded(json.RootElement);
    }

    private static void AssertExcluded(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                Assert.DoesNotContain(property.Name, new[] { "state", "serializedStateJson", "cardTextByCardName", "comboBadgeByCardName", "currentSnapshot" });
                AssertExcluded(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                AssertExcluded(item);
            }
        }
    }

    [Theory]
    [InlineData("private deck could not be imported")]
    [InlineData("service error")]
    public async Task CutLab_ErrorMessage_Exit4(string message)
    {
        using var fixture = new CutLabFixture { Result = new CutLabRunResult { ErrorMessage = message } };
        Assert.Equal(4, await fixture.InvokeAsync("--deck -"));
        using var json = fixture.Json();
        Assert.Equal("tool-error", json.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(message, json.RootElement.GetProperty("error").GetProperty("message").GetString());
    }

    [Fact]
    public async Task CutLab_NoResult_Exit4()
    {
        using var fixture = new CutLabFixture { Result = new CutLabRunResult() };
        Assert.Equal(4, await fixture.InvokeAsync("--deck -"));
        using var json = fixture.Json();
        Assert.Equal("tool-error", json.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal("no analysis produced", json.RootElement.GetProperty("error").GetProperty("message").GetString());
    }

    [Fact]
    public async Task CutLab_CommanderSelectionRequired_Exit0WithChoices()
    {
        using var fixture = new CutLabFixture
        {
            Result = new CutLabRunResult
            {
                Analysis = new CutLabAnalysisResult
                {
                    Facts = new CutLabAnalysisFacts { CommanderSelectionRequired = true, CommanderChoices = ["Atraxa", "Tymna"] },
                },
            },
        };
        Assert.Equal(0, await fixture.InvokeAsync("--deck -"));
        using var json = fixture.Json();
        var data = json.RootElement.GetProperty("data");
        Assert.True(data.GetProperty("commanderSelectionRequired").GetBoolean());
        Assert.Equal(2, data.GetProperty("commanderChoices").GetArrayLength());
        Assert.Equal("Tymna", data.GetProperty("commanderChoices")[1].GetString());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public async Task CutLab_InvalidBracket_Exit4(int bracket)
    {
        using var fixture = new CutLabFixture();
        Assert.Equal(4, await fixture.InvokeAsync($"--deck - --bracket {bracket}"));
        Assert.Null(fixture.Options);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public async Task CutLab_BracketBoundary_Accepted(int bracket)
    {
        using var fixture = new CutLabFixture();
        Assert.Equal(0, await fixture.InvokeAsync($"--deck - --bracket {bracket}"));
        Assert.Equal(bracket, fixture.Options!.Bracket);
    }

    private sealed class CutLabFixture : IDisposable, ICutLabRunService
    {
        private readonly AgentToolTestHost _host = new();
        private readonly StringWriter _stdout = new();
        public string? DeckSource { get; private set; }
        public CutLabAnalysisOptions? Options { get; private set; }
        public string? PriorStateJson { get; private set; }
        public CutLabRunResult Result { get; init; } = new() { Analysis = new CutLabAnalysisResult() };

        public Task<int> InvokeAsync(string options) =>
            _host.InvokeAsync<ICutLabRunService>($"tool cutlab --knowledge-source local {options}", this, _stdout);

        public JsonDocument Json() => JsonDocument.Parse(_stdout.ToString());

        public Task<CutLabRunResult> RunAsync(
            string? deckSource,
            CutLabAnalysisOptions options,
            string? priorStateJson = null,
            CancellationToken cancellationToken = default)
        {
            DeckSource = deckSource;
            Options = options;
            PriorStateJson = priorStateJson;
            return Task.FromResult(Result);
        }

        public void Dispose()
        {
            _host.Dispose();
        }
    }
}
