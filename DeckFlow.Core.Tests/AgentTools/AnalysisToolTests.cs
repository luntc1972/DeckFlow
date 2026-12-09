using System.CommandLine;
using System.Text.Json;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.FeatureFlags;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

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
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket cedh --ai-platform {platform} --question {question} --question {secondQuestion} --card \"Sol Ring\" --card \"Mana Vault\" --budget 75 --export-format moxfield --strategy-notes \"Fast combo\" --meta-notes \"Blue pods\""));
        var request = Assert.IsType<DeckAnalysisRequest>(fixture.Request);
        Assert.Equal(2, request.WorkflowStep);
        Assert.Equal(CommanderBracketCatalog.Find("cedh")!.Value, request.TargetCommanderBracket);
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
        Assert.Equal(4, await fixture.InvokeAsync($"--bracket cedh --question {known} --question bad-one --question bad-two"));
        AssertError(fixture, "input", "bad-one");
        AssertError(fixture, "input", "bad-two");
        Assert.Null(fixture.Request);
    }

    [Fact]
    public async Task Analysis_NormalizedQuestions_AcceptsCaseWhitespaceAndDuplicates()
    {
        using var fixture = new AnalysisFixture();
        var question = AnalysisQuestionCatalog.AllQuestions[0].Id.ToUpperInvariant();
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket cedh --question \" {question} \" --question {question}"));
        Assert.Equal(AnalysisQuestionCatalog.NormalizeSelections([question]), fixture.Request!.SelectedAnalysisQuestions);
    }

    [Fact]
    public async Task Analysis_UnknownBracket_Exit4InputListsValidValues()
    {
        using var fixture = new AnalysisFixture();
        Assert.Equal(4, await fixture.InvokeAsync("--bracket invalid --question general"));
        foreach (var bracket in CommanderBracketCatalog.Options)
        {
            AssertError(fixture, "input", bracket.Value);
        }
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
        Assert.Equal(4, await fixture.InvokeAsync($"--bracket cedh --question {AnalysisQuestionCatalog.AllQuestions[0].Id}"));
        AssertError(fixture, "tool-error", "private deck");
    }

    [Fact]
    public async Task Analysis_WarningWithDecklist_OkWithWarning()
    {
        using var fixture = new AnalysisFixture();
        fixture.Result = fixture.Result with { ImportWarning = "partial import" };
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket cedh --question {AnalysisQuestionCatalog.AllQuestions[0].Id}"));
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("partial import", json.RootElement.GetProperty("warnings")[0].GetString());
        Assert.Equal("partial import", json.RootElement.GetProperty("data").GetProperty("importWarning").GetString());
    }

    [Fact]
    public async Task Analysis_PublicUrl_RoutesDeckSource()
    {
        using var fixture = new AnalysisFixture();
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket cedh --question {AnalysisQuestionCatalog.AllQuestions[0].Id}", "https://moxfield.com/decks/example"));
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
        private ServiceProvider? _provider;
        public StringWriter Stdout { get; } = new();
        public DeckAnalysisRequest? Request { get; private set; }
        public DeckAnalysisPacketResult Result { get; set; } = new("summary", "title", "schema",
            "reference", "analysis packet", "set packet", "context", null,
            ResolvedCommanderName: "Commander", DecklistText: "1 Sol Ring");

        public Task<int> InvokeAsync(string options, string deck = "-") => new RootCommand
        {
            AgentToolCommands.Build(BuildHost, name => name == "MTG_DATA_DIR" ? Path.GetTempPath() : null,
                Stdout, new StringWriter(), new StringReader("1 Sol Ring")),
        }.InvokeAsync($"tool analysis --knowledge-source local --deck {deck} {options}");

        private ServiceProvider BuildHost(AgentToolHostOptions options)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IFeatureFlagStore, EmptyFlags>();
            services.AddSingleton<FeatureFlagCache>();
            services.AddSingleton<IFeatureFlagCache>(sp => sp.GetRequiredService<FeatureFlagCache>());
            services.AddSingleton<IDeckAnalysisPacketService>(this);
            _provider = services.BuildServiceProvider();
            return _provider;
        }

        public Task<DeckAnalysisPacketResult> BuildAsync(DeckAnalysisRequest request, CancellationToken cancellationToken = default)
        {
            Request = request;
            return Task.FromResult(Result);
        }

        public Task<string?> TryComputeCacheKeyAsync(DeckAnalysisRequest request, CancellationToken cancellationToken) =>
            Task.FromResult<string?>(null);

        public void Dispose()
        {
            _provider?.Dispose();
            SqliteConnection.ClearAllPools();
        }
    }

    private sealed class EmptyFlags : IFeatureFlagStore
    {
        public Task<IReadOnlyDictionary<string, bool>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, bool>>(new Dictionary<string, bool>());
        public Task SetEnabledAsync(string key, bool enabled, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
