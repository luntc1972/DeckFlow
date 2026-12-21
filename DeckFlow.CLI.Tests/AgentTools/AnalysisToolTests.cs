using System.Text.Json;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Models;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using Xunit;
using DeckFlow.Core.Analysis.Packets;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class AnalysisToolTests
{
    [Theory]
    [InlineData("claude", "Claude")]
    [InlineData("chatgpt", "ChatGPT")]
    public async Task Analysis_AllOptions_MapsRequestAndPacket(string platform, string key)
    {
        using var fixture = new AnalysisFixture();
        var question = AnalysisQuestionCatalog.AllQuestions[0].Id;
        var secondQuestion = AnalysisQuestionCatalog.AllQuestions[1].Id;
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket Unlimited --ai-platform {platform} --question {question} --question {secondQuestion} --card \"Sol Ring\" --card \"Mana Vault\" --budget 75 --export-format moxfield --strategy-notes \"Fast combo\" --meta-notes \"Blue pods\""));
        var request = Assert.IsType<DeckAnalysisRequest>(fixture.Request);
        Assert.Equal(2, request.WorkflowStep);
        Assert.Equal("Unlimited", request.TargetCommanderBracket);
        Assert.Equal(key, request.TargetAiPlatform);
        Assert.Equal(DeckInputSource.PasteText, request.DeckInputSource);
        Assert.Equal("1 Sol Ring", request.DeckText);
        Assert.Equal(AnalysisQuestionCatalog.NormalizeSelections([question, secondQuestion]), request.SelectedAnalysisQuestions);
        Assert.Equal(new[] { "Sol Ring", "Mana Vault" }, request.CardSpecificQuestionCardNames);
        Assert.Equal("75", request.BudgetUpgradeAmount);
        Assert.Equal("moxfield", request.DecklistExportFormat);
        Assert.Equal("Fast combo", request.StrategyNotes);
        Assert.Equal("Blue pods", request.MetaNotes);
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.Equal("analysis packet", json.RootElement.GetProperty("packet").GetString());
        var data = json.RootElement.GetProperty("data");
        Assert.Equal("Commander", data.GetProperty("resolvedCommanderName").GetString());
        Assert.Equal("1 Sol Ring", data.GetProperty("decklistText").GetString());
        Assert.Equal("reference", data.GetProperty("referenceText").GetString());
        Assert.Equal("schema", data.GetProperty("deckProfileSchemaJson").GetString());
        Assert.Equal("summary", data.GetProperty("inputSummary").GetString());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("importWarning").ValueKind);
    }

    [Fact]
    public async Task Analysis_UnknownQuestions_Exit4InputListsBadIds()
    {
        using var fixture = new AnalysisFixture();
        var known = AnalysisQuestionCatalog.AllQuestions[0].Id;
        Assert.Equal(4, await fixture.InvokeAsync($"--bracket Unlimited --question {known} --question bad-one --question bad-two"));
        AssertError(fixture, "input", "bad-one");
        AssertError(fixture, "input", "bad-two");
        Assert.Null(fixture.Request);
    }

    [Fact]
    public async Task Analysis_NormalizedQuestions_AcceptsCaseWhitespaceAndDuplicates()
    {
        using var fixture = new AnalysisFixture();
        var question = AnalysisQuestionCatalog.AllQuestions[0].Id.ToUpperInvariant();
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket Unlimited --question \" {question} \" --question {question}"));
        Assert.Equal(AnalysisQuestionCatalog.NormalizeSelections([question]), fixture.Request!.SelectedAnalysisQuestions);
    }

    [Theory]
    [InlineData("1", "Exhibition", 1)]
    [InlineData("2", "Battlecruiser", 2)]
    [InlineData("3", "Clash", 3)]
    [InlineData("4", "High-Power", 4)]
    [InlineData("5", "Unlimited", 5)]
    [InlineData("exhibition", "Exhibition", 1)]
    [InlineData("hIgH-pOwEr", "High-Power", 4)]
    [InlineData("unlimited", "Unlimited", 5)]
    [InlineData("5 ", "Unlimited", 5)]
    public async Task Analysis_TierNumberOrCurrentName_MapsCanonicalBracket(string bracket, string expected, int expectedTier)
    {
        using var fixture = new AnalysisFixture();
        var question = AnalysisQuestionCatalog.AllQuestions[0].Id;
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket \"{bracket}\" --question {question}"));
        var request = Assert.IsType<DeckAnalysisRequest>(fixture.Request);
        Assert.Equal(expected, request.TargetCommanderBracket);
        Assert.Equal(expectedTier, request.TargetCommanderBracketTier);
        Assert.Equal(CommanderRuleset.LoadEmbedded().RulesetId, request.CommanderRulesetId);
    }

    /// <summary>Verifies that retired bracket names report their current replacements.</summary>
    [Theory]
    [InlineData("Core", "2 (Battlecruiser)")]
    [InlineData("Upgraded", "3 (Clash)")]
    [InlineData("Optimized", "4 (High-Power)")]
    [InlineData("cEDH", "5 (Unlimited)")]
    [InlineData("optimized", "4 (High-Power)")]
    public async Task Analysis_RetiredBracket_Exit4IdentifiesReplacement(string bracket, string replacement)
    {
        using var fixture = new AnalysisFixture();
        Assert.Equal(4, await fixture.InvokeAsync($"--bracket {bracket} --question general"));
        AssertError(fixture, "input", $"'{bracket}' is a retired bracket name; use {replacement}. Valid values: 1 (Exhibition), 2 (Battlecruiser), 3 (Clash), 4 (High-Power), 5 (Unlimited).");
        Assert.Null(fixture.Request);
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("6")]
    public async Task Analysis_InvalidBracket_Exit4InputListsValidValues(string bracket)
    {
        using var fixture = new AnalysisFixture();
        Assert.Equal(4, await fixture.InvokeAsync($"--bracket {bracket} --question general"));
        AssertError(fixture, "input", "Unknown bracket. Valid values: 1 (Exhibition), 2 (Battlecruiser), 3 (Clash), 4 (High-Power), 5 (Unlimited).");
        Assert.Null(fixture.Request);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task Analysis_ImportWarningAndNoDecklist_Exit4ToolError(string? decklist)
    {
        using var fixture = new AnalysisFixture();
        fixture.Result = fixture.Result with { DecklistText = decklist, ImportWarning = "private deck" };
        Assert.Equal(4, await fixture.InvokeAsync($"--bracket Unlimited --question {AnalysisQuestionCatalog.AllQuestions[0].Id}"));
        AssertError(fixture, "tool-error", "private deck");
    }

    [Fact]
    public async Task Analysis_WarningWithDecklist_OkWithWarning()
    {
        using var fixture = new AnalysisFixture();
        fixture.Result = fixture.Result with { ImportWarning = "partial import" };
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket Unlimited --question {AnalysisQuestionCatalog.AllQuestions[0].Id}"));
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("partial import", json.RootElement.GetProperty("warnings")[0].GetString());
        Assert.Equal("partial import", json.RootElement.GetProperty("data").GetProperty("importWarning").GetString());
    }

    [Fact]
    public async Task Analysis_PublicUrl_RoutesDeckSource()
    {
        using var fixture = new AnalysisFixture();
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket Unlimited --question {AnalysisQuestionCatalog.AllQuestions[0].Id}", "https://moxfield.com/decks/example"));
        Assert.Equal(DeckInputSource.PublicUrl, fixture.Request!.DeckInputSource);
        Assert.Equal("https://moxfield.com/decks/example", fixture.Request.DeckUrl);
        Assert.Equal(string.Empty, fixture.Request.DeckText);
    }

    private static void AssertError(AnalysisFixture fixture, string code, string message)
    {
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.False(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(code, json.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Contains(message, json.RootElement.GetProperty("error").GetProperty("message").GetString());
    }

    private sealed class AnalysisFixture : IDisposable, IDeckAnalysisPacketService
    {
        private readonly AgentToolTestHost _host = new();
        public StringWriter Stdout { get; } = new();
        public DeckAnalysisRequest? Request { get; private set; }
        public DeckAnalysisPacketResult Result { get; set; } = new("summary", "title", "schema",
            "reference", "analysis packet", "set packet", "context", null,
            ResolvedCommanderName: "Commander", DecklistText: "1 Sol Ring");

        public Task<int> InvokeAsync(string options, string deck = "-") =>
            _host.InvokeAsync<IDeckAnalysisPacketService>($"tool analysis --knowledge-source local --deck {deck} {options}", this, Stdout);

        public Task<DeckAnalysisPacketResult> BuildAsync(DeckAnalysisRequest request, CancellationToken cancellationToken = default)
        {
            Request = request;
            return Task.FromResult(Result);
        }

        public Task<string?> TryComputeCacheKeyAsync(DeckAnalysisRequest request, CancellationToken cancellationToken) =>
            Task.FromResult<string?>(null);

        public void Dispose()
        {
            _host.Dispose();
        }
    }
}
