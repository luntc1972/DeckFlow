using System.CommandLine;
using System.Text.Json;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Models;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.FeatureFlags;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class DiffToolTests
{
    [Theory]
    [InlineData("archidekttomoxfield", "strict", "sourcetags", SyncDirection.ArchidektToMoxfield, MatchMode.Strict, CategorySyncMode.SourceTags)]
    [InlineData("MOXFIELDTOARCHIDEKT", "LOOSE", "TARGETCATEGORIES", SyncDirection.MoxfieldToArchidekt, MatchMode.Loose, CategorySyncMode.TargetCategories)]
    public async Task Diff_EnumsParsedCaseInsensitive(string direction, string mode, string categoryMode,
        SyncDirection expectedDirection, MatchMode expectedMode, CategorySyncMode expectedCategoryMode)
    {
        using var fixture = new DiffFixture();
        Assert.Equal(0, await fixture.InvokeAsync($"--direction {direction} --mode {mode} --category-sync-mode {categoryMode}"));
        var request = Assert.IsType<DeckDiffRequest>(fixture.Request);
        Assert.Equal(expectedDirection, request.Direction);
        Assert.Equal(expectedMode, request.Mode);
        Assert.Equal(expectedCategoryMode, request.CategorySyncMode);
        Assert.Equal(DeckInputSource.PublicUrl, request.MoxfieldInputSource);
        Assert.Equal("https://moxfield.com/decks/test", request.MoxfieldUrl);
        Assert.Equal(DeckInputSource.PasteText, request.ArchidektInputSource);
        Assert.Equal("1 Sol Ring", request.ArchidektText);
        Assert.Equal(1, fixture.Calls);
    }

    [Fact]
    public async Task Diff_NoDifferences_Exit0()
    {
        using var fixture = new DiffFixture();
        Assert.Equal(0, await fixture.InvokeAsync());
        using var json = fixture.Json();
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("packet").ValueKind);
        var data = json.RootElement.GetProperty("data");
        foreach (var name in new[] { "toAdd", "countMismatch", "onlyInArchidekt", "printingConflicts" })
        {
            Assert.Empty(data.GetProperty(name).EnumerateArray());
        }
        Assert.False(data.TryGetProperty("loadedDecks", out _));
        Assert.Equal(SyncDirection.MoxfieldToArchidekt, fixture.Request!.Direction);
        Assert.Equal(MatchMode.Loose, fixture.Request.Mode);
        Assert.Equal(CategorySyncMode.TargetCategories, fixture.Request.CategorySyncMode);
    }

    [Theory]
    [InlineData("MoxfieldToArchidekt")]
    [InlineData("ArchidektToMoxfield")]
    public async Task Diff_OutputTextsFromSharedBuilder(string direction)
    {
        var source = Entry("Source category", "cmm");
        var target = Entry("Target category", "mrd");
        using var fixture = new DiffFixture
        {
            Result = new DeckSyncResult(new DeckDiff([source], [target], [target],
                [new PrintingConflict { CardName = source.Name, MoxfieldVersion = source, ArchidektVersion = target }]),
                new LoadedDecks([source], [target])),
        };
        Assert.Equal(0, await fixture.InvokeAsync($"--direction {direction} --mode strict"));
        var expected = DeckSyncOutputBuilder.Build(fixture.Request!, fixture.Result);
        using var json = fixture.Json();
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(expected.DeltaText, data.GetProperty("deltaText").GetString());
        Assert.Equal(expected.FullImportText, data.GetProperty("fullImportText").GetString());
        Assert.Equal(expected.ReportText, data.GetProperty("reportText").GetString());
        Assert.Equal(expected.InstructionsText, data.GetProperty("instructionsText").GetString());
        Assert.Equal(source.Name, data.GetProperty("toAdd")[0].GetProperty("name").GetString());
        Assert.Equal(target.SetCode, data.GetProperty("countMismatch")[0].GetProperty("setCode").GetString());
        Assert.Equal(target.Category, data.GetProperty("onlyInArchidekt")[0].GetProperty("category").GetString());
        Assert.Equal(source.SetCode, data.GetProperty("printingConflicts")[0].GetProperty("moxfieldVersion").GetProperty("setCode").GetString());
    }

    [Fact]
    public async Task Diff_CategorySyncModeChangesFullImportText()
    {
        var result = new DeckSyncResult(new DeckDiff([], [], [], []),
            new LoadedDecks([Entry("Source category")], [Entry("Target category")]));
        using var target = new DiffFixture { Result = result };
        using var source = new DiffFixture { Result = result };
        Assert.Equal(0, await target.InvokeAsync("--category-sync-mode TargetCategories"));
        Assert.Equal(0, await source.InvokeAsync("--category-sync-mode SourceTags"));
        using var targetJson = target.Json();
        using var sourceJson = source.Json();
        var targetText = targetJson.RootElement.GetProperty("data").GetProperty("fullImportText").GetString();
        var sourceText = sourceJson.RootElement.GetProperty("data").GetProperty("fullImportText").GetString();
        Assert.Equal(DeckSyncOutputBuilder.Build(target.Request!, result).FullImportText, targetText);
        Assert.Equal(DeckSyncOutputBuilder.Build(source.Request!, result).FullImportText, sourceText);
        Assert.NotEqual(targetText, sourceText);
        Assert.Contains("Target category", targetText);
        Assert.Contains("Source category", sourceText);
    }

    [Fact]
    public async Task Diff_BothInputsStdin_Exit4Input_StdinUnread()
    {
        using var fixture = new DiffFixture { Stdin = new UnreadableInput() };
        Assert.Equal(4, await fixture.InvokeAsync(inputs: "--moxfield - --archidekt -"));
        using var json = fixture.Json();
        Assert.False(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("input", json.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(0, fixture.Calls);
    }

    private static DeckEntry Entry(string category, string set = "cmm") => new()
    {
        Name = "Sol Ring",
        NormalizedName = "sol ring",
        Quantity = 1,
        Board = "main",
        SetCode = set,
        CollectorNumber = "1",
        Category = category,
    };

    private sealed class DiffFixture : IDisposable, IDeckSyncService
    {
        private ServiceProvider? _provider;
        public StringWriter Stdout { get; } = new();
        public TextReader Stdin { get; init; } = new StringReader("1 Sol Ring");
        public DeckDiffRequest? Request { get; private set; }
        public int Calls { get; private set; }
        public DeckSyncResult Result { get; init; } = new(new DeckDiff([], [], [], []), new LoadedDecks([], []));

        public Task<int> InvokeAsync(string options = "", string inputs = "--moxfield https://moxfield.com/decks/test --archidekt -") => new RootCommand
        {
            AgentToolCommands.Build(BuildHost, name => name == "MTG_DATA_DIR" ? Path.GetTempPath() : null,
                Stdout, new StringWriter(), Stdin),
        }.InvokeAsync($"tool diff --knowledge-source local {inputs} {options}");

        public JsonDocument Json() => JsonDocument.Parse(Stdout.ToString());

        private ServiceProvider BuildHost(AgentToolHostOptions options)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IFeatureFlagStore, EmptyFlags>();
            services.AddSingleton<FeatureFlagCache>();
            services.AddSingleton<IFeatureFlagCache>(sp => sp.GetRequiredService<FeatureFlagCache>());
            services.AddSingleton<IDeckSyncService>(this);
            _provider = services.BuildServiceProvider();
            return _provider;
        }

        public Task<DeckSyncResult> CompareDecksAsync(DeckDiffRequest request, CancellationToken cancellationToken = default)
        {
            Request = request;
            Calls++;
            return Task.FromResult(Result);
        }

        public void Dispose()
        {
            _provider?.Dispose();
            SqliteConnection.ClearAllPools();
        }
    }

    private sealed class UnreadableInput : TextReader
    {
        public override string ReadToEnd() => throw new InvalidOperationException("stdin must remain unread");
    }

    private sealed class EmptyFlags : IFeatureFlagStore
    {
        public Task<IReadOnlyDictionary<string, bool>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, bool>>(new Dictionary<string, bool>());
        public Task SetEnabledAsync(string key, bool enabled, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
