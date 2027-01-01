using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.CLI.AgentTools.Rulings;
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

    [Fact]
    public async Task CutLab_NoDeckName_OmitsDeckRulings()
    {
        using var fixture = new CutLabFixture();

        Assert.Equal(0, await fixture.InvokeAsync("--deck -"));

        using var json = fixture.Json();
        Assert.False(json.RootElement.GetProperty("data").TryGetProperty("deckRulings", out _));
    }

    [Theory]
    [InlineData(false, "none")]
    [InlineData(true, "alpha, zeta")]
    public async Task CutLab_DeckWithoutRulings_WarnsAndReportsEmptyLists(bool otherDecks, string available)
    {
        using var rulings = new RulingToolTestFixture();
        if (otherDecks)
        {
            rulings.Save("Sol Ring", "zeta");
            rulings.Save("Arcane Signet", "alpha");
        }
        using var fixture = new CutLabFixture();

        Assert.Equal(0, await fixture.InvokeAsync($"--deck - --deck-name empty --rulings-dir \"{rulings.FolderPath}\""));

        Assert.Null(Assert.IsType<CutLabAnalysisOptions>(fixture.Options).PriorState);
        using var json = fixture.Json();
        var warning = Assert.Single(json.RootElement.GetProperty("warnings").EnumerateArray());
        Assert.Equal($"No rulings are saved for deck 'empty'. Decks with rulings: {available}.", warning.GetString());
        var report = json.RootElement.GetProperty("data").GetProperty("deckRulings");
        Assert.Equal("empty", report.GetProperty("deckName").GetString());
        Assert.Equal(rulings.FolderPath, report.GetProperty("rulingsFolder").GetString());
        Assert.Empty(report.GetProperty("applied").EnumerateArray());
        Assert.Empty(report.GetProperty("notApplied").EnumerateArray());
    }

    [Fact]
    public async Task CutLab_DeckWithTwoRulings_PassesOrderedOverridesInCoreEmptyState()
    {
        using var rulings = new RulingToolTestFixture();
        rulings.Save("Sol Ring", "example");
        rulings.Store.Save(new RulingException
        {
            Name = "Arcane Signet",
            Add = ["draw"],
            Remove = ["interaction-targeted", "interaction-mass"],
            Reason = "Test ruling with distinct role changes.",
        }, saveToWaitingList: false, deckName: "example", nameChecked: false, savedBy: RulingSavedBy.Owner);
        using var baseline = new CutLabFixture();
        using var fixture = new CutLabFixture();
        const string options = "--deck - --primary-plan ramp --secondary-plan draw --bracket 3 --play-experience casual --commander Atraxa --include-sideboard --include-maybeboard";

        Assert.Equal(0, await baseline.InvokeAsync(options));
        Assert.Equal(0, await fixture.InvokeAsync($"{options} --deck-name EXAMPLE --rulings-dir \"{rulings.FolderPath}\""));

        var actual = Assert.IsType<CutLabAnalysisOptions>(fixture.Options);
        var prior = Assert.IsType<CutLabState>(actual.PriorState);
        Assert.Equal(CutLabStateSerializer.Deserialize(null).BracketScale, prior.BracketScale);
        Assert.Collection(prior.RoleOverrides, first =>
        {
            Assert.Equal("Sol Ring", first.Name);
            Assert.Equal(new[] { "ramp" }, first.Added);
            Assert.Equal(new[] { "wincons" }, first.Removed);
        }, second =>
        {
            Assert.Equal("Arcane Signet", second.Name);
            Assert.Equal(new[] { "draw" }, second.Added);
            Assert.Equal(new[] { "interaction-targeted", "interaction-mass" }, second.Removed);
        });
        Assert.Equal(baseline.Options, actual with { PriorState = null });
    }

    [Fact]
    public async Task CutLab_DeckWithRulings_ReportsAppliedAndCommanderOutcomes()
    {
        using var rulings = new RulingToolTestFixture();
        rulings.Save("Sol Ring", "example");
        rulings.Save("Atraxa", "example");
        using var fixture = new CutLabFixture { Result = RulingRunResult() };

        Assert.Equal(0, await fixture.InvokeAsync($"--deck - --deck-name example --rulings-dir \"{rulings.FolderPath}\""));

        using var json = fixture.Json();
        var report = json.RootElement.GetProperty("data").GetProperty("deckRulings");
        var applied = Assert.Single(report.GetProperty("applied").EnumerateArray());
        Assert.Equal("Sol Ring", applied.GetProperty("card").GetString());
        Assert.Equal(new[] { "ramp" }, applied.GetProperty("add").Deserialize<string[]>());
        Assert.Equal(new[] { "wincons" }, applied.GetProperty("remove").Deserialize<string[]>());
        Assert.Equal(new[] { "ramp" }, applied.GetProperty("reportedRoles").Deserialize<string[]>());
        Assert.True(applied.GetProperty("nameChecked").GetBoolean());
        var notApplied = Assert.Single(report.GetProperty("notApplied").EnumerateArray());
        Assert.Equal("Atraxa", notApplied.GetProperty("card").GetString());
        Assert.Equal("commander", notApplied.GetProperty("reason").GetString());
        Assert.Equal(new[] { "ramp" }, notApplied.GetProperty("missingAdds").Deserialize<string[]>());
        Assert.Equal(new[] { "wincons" }, notApplied.GetProperty("remainingRemoves").Deserialize<string[]>());
    }

    [Fact]
    public async Task CutLab_MissingRulingsFolder_RefusesWithoutCallingService()
    {
        using var rulings = new RulingToolTestFixture();
        using var fixture = new CutLabFixture();
        string missing = Path.Combine(rulings.FolderPath, "missing");

        Assert.Equal(4, await fixture.InvokeAsync($"--deck - --deck-name example --rulings-dir \"{missing}\""));

        Assert.Null(fixture.Options);
        using var json = fixture.Json();
        Assert.Equal("Specify an existing rulings folder with --rulings-dir or DECKFLOW_RULINGS_DIR.",
            json.RootElement.GetProperty("error").GetProperty("message").GetString());
    }

    /// <summary>Checks that an invalid deck name is refused before analysis starts.</summary>
    [Fact]
    public async Task CutLab_InvalidDeckName_RefusesWithoutCallingService()
    {
        using var rulings = new RulingToolTestFixture();
        using var fixture = new CutLabFixture();

        int exitCode = await fixture.InvokeAsync($"--deck - --deck-name bad_name --rulings-dir \"{rulings.FolderPath}\"");

        Assert.Null(fixture.Options);
        using var json = fixture.Json();
        RulingToolTestFixture.AssertInputError((exitCode, json.RootElement),
            "The deck name must match ^[a-z0-9]+(-[a-z0-9]+)*$ and be at most 64 characters. No analysis was run.");
    }

    [Fact]
    public async Task CutLab_RulingsDirWithoutDeckName_RefusesWithoutCallingService()
    {
        using var rulings = new RulingToolTestFixture();
        using var fixture = new CutLabFixture();

        Assert.Equal(4, await fixture.InvokeAsync($"--deck - --rulings-dir \"{rulings.FolderPath}\""));

        Assert.Null(fixture.Options);
        using var json = fixture.Json();
        Assert.Equal("--rulings-dir requires --deck-name.", json.RootElement.GetProperty("error").GetProperty("message").GetString());
    }

    [Fact]
    public async Task CutLab_SameResultWithAndWithoutDeckNames_PreservesExistingDataAndWarnings()
    {
        using var rulings = new RulingToolTestFixture();
        rulings.Save("Sol Ring", "example");
        var result = RulingRunResult();
        using var baseline = new CutLabFixture { Result = result };
        using var empty = new CutLabFixture { Result = result };
        using var saved = new CutLabFixture { Result = result };
        string folder = $"--rulings-dir \"{rulings.FolderPath}\"";

        Assert.Equal(0, await baseline.InvokeAsync("--deck -"));
        Assert.Equal(0, await empty.InvokeAsync($"--deck - --deck-name empty {folder}"));
        Assert.Equal(0, await saved.InvokeAsync($"--deck - --deck-name example {folder}"));

        using var baselineJson = baseline.Json();
        using var emptyJson = empty.Json();
        using var savedJson = saved.Json();
        var baselineData = baselineJson.RootElement.GetProperty("data").Deserialize<JsonObject>()!;
        var emptyData = emptyJson.RootElement.GetProperty("data").Deserialize<JsonObject>()!;
        var savedData = savedJson.RootElement.GetProperty("data").Deserialize<JsonObject>()!;
        Assert.True(emptyData.Remove("deckRulings"));
        Assert.True(savedData.Remove("deckRulings"));
        Assert.True(JsonNode.DeepEquals(baselineData, emptyData));
        Assert.True(JsonNode.DeepEquals(baselineData, savedData));
        Assert.Equal(new[] { "import warning" }, baselineJson.RootElement.GetProperty("warnings").Deserialize<string[]>());
        Assert.Equal(new[] { "import warning", "No rulings are saved for deck 'empty'. Decks with rulings: example." },
            emptyJson.RootElement.GetProperty("warnings").Deserialize<string[]>());
    }

    [Fact]
    public async Task CutLab_DataWithDeckRulings_ExcludesForbiddenMembers()
    {
        using var rulings = new RulingToolTestFixture();
        rulings.Save("Sol Ring", "example");
        rulings.Save("Atraxa", "example");
        using var fixture = new CutLabFixture { Result = RulingRunResult() with { SerializedStateJson = "private state" } };

        Assert.Equal(0, await fixture.InvokeAsync($"--deck - --deck-name example --rulings-dir \"{rulings.FolderPath}\""));

        using var json = fixture.Json();
        var data = json.RootElement.GetProperty("data");
        Assert.True(data.TryGetProperty("deckRulings", out _));
        AssertExcluded(data);
    }

    [Theory]
    [InlineData("service error")]
    [InlineData(null)]
    public async Task CutLab_UnsuccessfulRunWithDeckName_ReportsErrorAndNoData(string? error)
    {
        using var rulings = new RulingToolTestFixture();
        rulings.Save("Sol Ring", "example");
        using var fixture = new CutLabFixture { Result = new CutLabRunResult { ErrorMessage = error } };

        Assert.Equal(4, await fixture.InvokeAsync($"--deck - --deck-name example --rulings-dir \"{rulings.FolderPath}\""));

        using var json = fixture.Json();
        Assert.Equal(error ?? "no analysis produced", json.RootElement.GetProperty("error").GetProperty("message").GetString());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("data").ValueKind);
    }

    private static CutLabRunResult RulingRunResult() => new()
    {
        DeckName = "Imported deck",
        Warnings = ["import warning"],
        Analysis = new CutLabAnalysisResult
        {
            Facts = new CutLabAnalysisFacts
            {
                HasResult = true,
                CardCount = 102,
                BoardCounts = new BoardCounts { MainboardCount = 102 },
                State = new CutLabState
                {
                    Pool = [new CutLabPoolCard { Name = "Sol Ring" }, new CutLabPoolCard { Name = "Atraxa", IsCommander = true }],
                },
                RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>>
                {
                    ["Sol Ring"] = ["ramp"],
                    ["Atraxa"] = ["wincons"],
                },
                ResolvedFloors = [new CutLabResolvedFloor { Role = "ramp", Floor = 10 }],
                Findings = new CutLabStructuralFindingsResult(
                    [new CutLabFinding(CutLabFindingKind.CurveCongestion, "Crowded curve", "Trim expensive cards",
                        [new CutLabFindingEvidence("Sol Ring", 1)])], true, true),
                InitialProposalDeltas = new CutLabProposalDeltas { CardName = "Sol Ring", ChangedFamilyCount = 2 },
            },
            RoundPlan = new CutLabRoundPlan { Queue = [], CardsRemainingToTarget = 2 },
        },
    };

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
