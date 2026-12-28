using System.Text.Json;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Web.Models;
using Xunit;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class ManabaseToolTests
{
    [Theory]
    [InlineData("https://archidekt.com/decks/123", DeckInputSource.PublicUrl, "focused", ManabaseMode.Focused)]
    [InlineData("-", DeckInputSource.PasteText, "cedh", ManabaseMode.Cedh)]
    public async Task Manabase_RequestMappedAndRunServiceCalled(string deck, DeckInputSource source, string mode, ManabaseMode expectedMode)
    {
        using var fixture = new ManabaseFixture();
        Assert.Equal(0, await fixture.InvokeAsync($"--deck {deck} --mode {mode} --commander Atraxa --deck-name Example"));
        var request = Assert.IsType<ManabaseRunRequest>(fixture.Request);
        Assert.Equal(source == DeckInputSource.PublicUrl ? deck : "1 Sol Ring", request.DeckSource);
        Assert.Equal(expectedMode, request.Mode);
        Assert.Null(request.Bracket);
        Assert.Equal("Atraxa", request.SelectedCommander);
        Assert.Equal("Example", request.DeckName);
        Assert.Equal(CommanderImportance.Standard, request.CommanderImportance);
        Assert.Equal(string.Empty, request.CostOverridesText);
        Assert.Equal(string.Empty, request.CompanionName);
        Assert.Equal(1, fixture.Calls);
        Assert.Null(fixture.Tracker);
        using var json = fixture.Json();
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("manabase", json.RootElement.GetProperty("tool").GetString());
        Assert.Equal("swap packet", json.RootElement.GetProperty("packet").GetString());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    public async Task Manabase_BracketOutOfRange_Exit4Input(int bracket)
    {
        using var fixture = new ManabaseFixture();
        Assert.Equal(4, await fixture.InvokeAsync($"--deck - --bracket {bracket}"));
        Assert.Equal(0, fixture.Calls);
        using var json = fixture.Json();
        Assert.Equal("input", json.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public async Task Manabase_ExplicitBracketAndDefaultMode_Mapped(int bracket)
    {
        using var fixture = new ManabaseFixture();
        Assert.Equal(0, await fixture.InvokeAsync($"--deck - --bracket {bracket}"));
        Assert.Equal(bracket, fixture.Request!.Bracket);
        Assert.Equal(ManabaseMode.Casual, fixture.Request.Mode);
    }

    [Fact]
    public async Task Manabase_CommanderSelectionRequired_Exit0WithChoices()
    {
        using var fixture = new ManabaseFixture
        {
            Analysis = Analysis() with
            {
                CommanderSelectionRequired = true,
                CommanderChoices = ["Atraxa", "Tymna"],
                PromptSwapPrompt = string.Empty,
                ImportWarning = "Choose a commander",
            },
        };
        Assert.Equal(0, await fixture.InvokeAsync("--deck -"));
        using var json = fixture.Json();
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
        var data = json.RootElement.GetProperty("data");
        Assert.True(data.GetProperty("commanderSelectionRequired").GetBoolean());
        Assert.Equal(new[] { "Atraxa", "Tymna" }, data.GetProperty("commanderChoices").EnumerateArray().Select(x => x.GetString()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Manabase_EmptySwapPrompt_PacketNull(string prompt)
    {
        using var fixture = new ManabaseFixture { Analysis = Analysis() with { PromptSwapPrompt = prompt } };
        Assert.Equal(0, await fixture.InvokeAsync("--deck -"));
        using var json = fixture.Json();
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("packet").ValueKind);
    }

    [Fact]
    public async Task Manabase_ResultWithBracket_IncludesRulesetIdentity()
    {
        using var fixture = new ManabaseFixture();
        Assert.Equal(0, await fixture.InvokeAsync("--deck -"));
        using var json = fixture.Json();
        var data = json.RootElement.GetProperty("data");
        var ruleset = CommanderRuleset.LoadEmbedded();
        Assert.Equal(ruleset.RulesetId, data.GetProperty("commanderRulesetId").GetString());
        Assert.Equal(FormattableString.Invariant($"{ruleset.EffectiveDate:yyyy-MM-dd}"), data.GetProperty("commanderRulesetDate").GetString());
    }

    [Fact]
    public async Task Manabase_ShowFlagsAbsentFromJson()
    {
        using var fixture = new ManabaseFixture { Analysis = Analysis() with { ShowPlainLanguage = true, ShowFocusedTier = true } };
        Assert.Equal(0, await fixture.InvokeAsync("--deck -"));
        using var json = fixture.Json();
        var data = json.RootElement.GetProperty("data");
        Assert.DoesNotContain(data.EnumerateObject(), property => property.Name.StartsWith("show", StringComparison.OrdinalIgnoreCase));
        Assert.False(data.TryGetProperty("focusedTierEnabled", out _));
        Assert.False(data.TryGetProperty("baselineEnabled", out _));
        Assert.Equal("unresolved card", data.GetProperty("unresolved")[0].GetString());
        Assert.Equal("import notice", data.GetProperty("importWarning").GetString());
        Assert.Equal("ignored override", data.GetProperty("notAppliedOverrides")[0].GetString());
        Assert.Equal(3, data.GetProperty("requestedBracket").GetInt32());
        Assert.Equal("Auto", data.GetProperty("requestedBracketSource").GetString());
        Assert.Equal("import notice", json.RootElement.GetProperty("warnings")[0].GetString());
    }

    [Fact]
    public async Task Manabase_NullRequestedBracket_Preserved()
    {
        using var fixture = new ManabaseFixture { RequestedBracket = null, RequestedBracketSource = null };
        Assert.Equal(0, await fixture.InvokeAsync("--deck -"));
        using var json = fixture.Json();
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(JsonValueKind.Null, data.GetProperty("requestedBracket").ValueKind);
        Assert.Equal(JsonValueKind.Null, data.GetProperty("requestedBracketSource").ValueKind);
    }

    [Fact]
    public async Task Manabase_ImportFails_Exit4ToolErrorWithServiceMessage()
    {
        using var fixture = new ManabaseFixture { ErrorMessage = "Private Moxfield deck could not be imported" };
        Assert.Equal(4, await fixture.InvokeAsync("--deck https://moxfield.com/decks/private"));
        using var json = fixture.Json();
        Assert.False(json.RootElement.GetProperty("ok").GetBoolean());
        var error = json.RootElement.GetProperty("error");
        Assert.Equal("tool-error", error.GetProperty("code").GetString());
        Assert.Equal(fixture.ErrorMessage, error.GetProperty("message").GetString());
    }

    [Theory]
    [InlineData(false, ManabaseMode.Casual, "casual")]
    [InlineData(true, ManabaseMode.Focused, "focused")]
    public async Task Manabase_FocusedMode_ReportsEffectiveModeAndDowngrade(bool focusedTierEnabled, ManabaseMode returnedMode, string effectiveMode)
    {
        using var fixture = new ManabaseFixture { FocusedTierEnabled = focusedTierEnabled, EffectiveMode = returnedMode };
        Assert.Equal(0, await fixture.InvokeAsync("--deck - --mode focused"));
        using var json = fixture.Json();
        Assert.Equal(effectiveMode, json.RootElement.GetProperty("data").GetProperty("effectiveMode").GetString());
        Assert.Equal(ManabaseMode.Focused, fixture.Request!.Mode);
        var warnings = json.RootElement.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()).ToArray();
        if (focusedTierEnabled)
        {
            Assert.DoesNotContain("Focused mode is disabled; Casual mode ran instead.", warnings);
        }
        else
        {
            Assert.Contains("Focused mode is disabled; Casual mode ran instead.", warnings);
        }
    }

    [Fact]
    public async Task Manabase_CommanderDeadline_MapsRequestAndEmitsGoal()
    {
        using var fixture = new ManabaseFixture
        {
            Analysis = Analysis() with
            {
                Report = new ManabaseReport
                {
                    ActualLands = 32,
                    TargetLands = 34,
                    ColorFindings = [],
                    Summary = "summary",
                    CommanderDeadlines =
                    [
                        new CommanderDeadlineResult("Atraxa", 4, 100, 53, 31, 16, 99, 32, 4, 1, true, 31, 11, 95),
                    ],
                },
            },
        };

        Assert.Equal(0, await fixture.InvokeAsync("--deck - --commander-by-turn 4"));
        Assert.Equal(4, Assert.IsType<ManabaseRunRequest>(fixture.Request).CommanderByTurn);
        using var json = fixture.Json();
        var goal = json.RootElement.GetProperty("data").GetProperty("report").GetProperty("commanderDeadlines")[0];
        Assert.Equal(53, goal.GetProperty("playablePercent").GetDouble());
        Assert.Equal(16, goal.GetProperty("colorShortTrials").GetInt32());
        Assert.False(goal.TryGetProperty("answerHold", out _));
        Assert.Null(Assert.IsType<ManabaseRunRequest>(fixture.Request).HoldAnswerName);
        var packet = json.RootElement.GetProperty("packet").GetString();
        Assert.Contains("swap packet", packet);
        Assert.Contains("Atraxa by turn 4", packet);
        Assert.Contains("53/100 trials", packet);
    }

    [Fact]
    public async Task Manabase_CommanderDeadlineOmitted_KeepsLegacyReportAndPacket()
    {
        using var fixture = new ManabaseFixture
        {
            Analysis = Analysis() with
            {
                Report = new ManabaseReport { ActualLands = 32, TargetLands = 34, ColorFindings = [], Summary = "summary" },
            },
        };

        Assert.Equal(0, await fixture.InvokeAsync("--deck -"));
        Assert.Null(Assert.IsType<ManabaseRunRequest>(fixture.Request).CommanderByTurn);
        using var json = fixture.Json();
        Assert.False(json.RootElement.GetProperty("data").GetProperty("report").TryGetProperty("commanderDeadlines", out _));
        Assert.Equal("swap packet", json.RootElement.GetProperty("packet").GetString());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Manabase_CommanderDeadlineNonPositive_RejectsInput(int turn)
    {
        using var fixture = new ManabaseFixture();
        Assert.Equal(4, await fixture.InvokeAsync($"--deck - --commander-by-turn {turn}"));
        Assert.Equal(0, fixture.Calls);
        using var json = fixture.Json();
        Assert.Contains("positive turn", json.RootElement.GetProperty("error").GetProperty("message").GetString());
    }

    [Fact]
    public async Task Manabase_HoldAnswer_MapsRequestAndReportsUnscoredBounds()
    {
        using var fixture = new ManabaseFixture
        {
            Analysis = Analysis() with
            {
                Report = new ManabaseReport
                {
                    ActualLands = 32,
                    TargetLands = 34,
                    ColorFindings = [],
                    Summary = "summary",
                    CommanderDeadlines =
                    [
                        new CommanderDeadlineResult("Atraxa", 4, 100, 53, 31, 16, 99, 32, 4, 1, true, 31, 11, 95)
                        {
                            AnswerHold = new CommanderAnswerHoldResult("Swan Song", 100, 47, 12, 25, 9, 6, 1, null),
                        },
                    ],
                },
            },
        };

        Assert.Equal(0, await fixture.InvokeAsync("--deck - --commander-by-turn 4 --hold-answer \"Swan Song\""));
        Assert.Equal("Swan Song", Assert.IsType<ManabaseRunRequest>(fixture.Request).HoldAnswerName);
        using var json = fixture.Json();
        var hold = json.RootElement.GetProperty("data").GetProperty("report").GetProperty("commanderDeadlines")[0]
            .GetProperty("answerHold");
        Assert.Equal(7, hold.GetProperty("unscoredTrials").GetInt32());
        Assert.Equal(12, hold.GetProperty("playableLowerBoundPercent").GetDouble());
        Assert.Equal(19, hold.GetProperty("playableUpperBoundPercent").GetDouble());
        var packet = json.RootElement.GetProperty("packet").GetString();
        Assert.Contains("Hold Swan Song", packet);
        Assert.Contains("12/100 verified holds", packet);
    }

    [Fact]
    public async Task Manabase_HoldAnswerWithoutDeadline_RejectsInput()
    {
        using var fixture = new ManabaseFixture();

        Assert.Equal(4, await fixture.InvokeAsync("--deck - --hold-answer \"Swan Song\""));
        Assert.Equal(0, fixture.Calls);
        using var json = fixture.Json();
        Assert.Contains("--commander-by-turn", json.RootElement.GetProperty("error").GetProperty("message").GetString());
    }

    private static ManabaseAnalysisResult Analysis() =>
        new(null, "summary", ["unresolved card"], "import notice", "swap packet", [], null, null, false);

    private sealed class ManabaseFixture : IDisposable, IManabaseRunService
    {
        private readonly AgentToolTestHost _host = new();
        public StringWriter Stdout { get; } = new();
        public IManabaseRunRequest? Request { get; private set; }
        public ManabaseStageTracker? Tracker { get; private set; }
        public CancellationToken CancellationToken { get; private set; }
        public int Calls { get; private set; }
        public bool FocusedTierEnabled { get; init; } = true;
        public ManabaseMode EffectiveMode { get; init; } = ManabaseMode.Casual;
        public string? ErrorMessage { get; init; }
        public ManabaseAnalysisResult Analysis { get; init; } = ManabaseToolTests.Analysis();
        public int? RequestedBracket { get; init; } = 3;
        public ManabaseBracketSource? RequestedBracketSource { get; init; } = ManabaseBracketSource.Auto;

        public Task<int> InvokeAsync(string options) =>
            _host.InvokeAsync<IManabaseRunService>($"tool manabase --knowledge-source local {options}", this, Stdout);

        public JsonDocument Json() => JsonDocument.Parse(Stdout.ToString());

        public bool IsFocusedTierEnabled() => FocusedTierEnabled;
        public bool IsBaselineFlagEnabled() => true;
        public bool IsValidBracket(int bracket) => bracket is >= 2 and <= 5;
        public void NormalizeKnobs(IManabaseRunRequest request, bool focusedTierEnabled)
            => throw new NotSupportedException();

        // Why: the CLI source tool never has a loaded deck; only the source run is exercised here.
        public Task<ManabaseRunResult> RunLoadedDeckAsync(IManabaseRunRequest request, DeckSourceLoadResult loadedDeck,
            ManabaseStageTracker? stageTracker, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ManabaseRunResult> RunAsync(IManabaseRunRequest request, ManabaseStageTracker? stageTracker,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            Request = request;
            Tracker = stageTracker;
            CancellationToken = cancellationToken;
            if (ErrorMessage is not null)
            {
                throw new InvalidOperationException(ErrorMessage);
            }

            return Task.FromResult(new ManabaseRunResult(Analysis, ["ignored override"], RequestedBracket, RequestedBracketSource, FocusedTierEnabled, true, EffectiveMode));
        }

        public void Dispose()
        {
            _host.Dispose();
        }
    }
}
