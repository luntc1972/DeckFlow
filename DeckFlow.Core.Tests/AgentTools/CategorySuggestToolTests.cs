using System.Text.Json;
using DeckFlow.CLI.AgentTools.Commands;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Models;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Categories;
using Xunit;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class CategorySuggestToolTests
{
    [Fact]
    public void Map_CategorySuggestionResult_UsesSharedPresentation()
    {
        var result = new CategorySuggestionResult("Card", ["Draw"], ["Ramp"], ["Ramp"], ["Removal"],
            new Dictionary<string, int> { ["Draw"] = 6, ["Ramp"] = 4 },
            new CardDeckTotals(10, new Dictionary<string, int> { ["main"] = 8 }), ["cached", "tagger"], false);
        var expected = CategorySuggestionPresentation.Build(result);
        var outcome = CategorySuggestTool.Map(result);
        var data = Assert.IsType<CategorySuggestData>(outcome.Data);
        Assert.Equal(result.CardName, data.CardName);
        Assert.Equal(result.ExactCategories, data.ExactCategories);
        Assert.Equal(result.InferredCategories, data.InferredCategories);
        Assert.Equal(result.EdhrecCategories, data.EdhrecCategories);
        Assert.Equal(result.TaggerCategories, data.TaggerCategories);
        Assert.Equal(result.CategoryDeckCounts, data.CategoryDeckCounts);
        Assert.Equal(result.UsedSources, data.UsedSources);
        Assert.False(data.NothingFound);
        Assert.Equal(expected.RankedRows.Select(r => (r.Category, r.DeckCount, r.Percent, r.SourceCount, r.SourceTotal)),
            data.RankedCategories.Select(r => (r.Category, r.DeckCount, r.Percent, r.SourceCount, r.SourceTotal)));
        Assert.Equal(expected.MergedCategoriesText, data.MergedCategoriesText);
        Assert.Equal(expected.NoSuggestionsMessage, data.NoSuggestionsMessage);
        Assert.Null(outcome.Packet);
        Assert.Null(outcome.ErrorMessage);
    }

    [Fact]
    public async Task Map_CategorySuggestionResult_NothingFound_OkTrue()
    {
        using var fixture = new KnowledgeToolFixture();
        Assert.Equal(0, await fixture.InvokeAsync("tool category-suggest --knowledge-source local --card Card"));
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
        var data = json.RootElement.GetProperty("data");
        Assert.True(data.GetProperty("nothingFound").GetBoolean());
        Assert.Equal(CategorySuggestionPresentation.Build(fixture.SuggestionResult).NoSuggestionsMessage,
            data.GetProperty("noSuggestionsMessage").GetString());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("packet").ValueKind);
    }

    [Fact]
    public void Map_CardDeckTotals_KeepsTotalAndBoardCounts()
    {
        var result = CategorySuggestionResult.Empty("Card") with
        {
            CardDeckTotals = new CardDeckTotals(12, new Dictionary<string, int> { ["main"] = 9, ["side"] = 3 }),
        };
        var data = Assert.IsType<CategorySuggestData>(CategorySuggestTool.Map(result).Data);
        Assert.Equal(12, data.CardDeckTotals.TotalDeckCount);
        Assert.Equal(result.CardDeckTotals.BoardDeckCounts, data.CardDeckTotals.BoardDeckCounts);
    }

    [Theory]
    [InlineData("cached", CategorySuggestionMode.CachedData)]
    [InlineData("reference", CategorySuggestionMode.ReferenceDeck)]
    [InlineData("tagger", CategorySuggestionMode.ScryfallTagger)]
    [InlineData("all", CategorySuggestionMode.All)]
    public async Task CategorySuggest_ModeMapsToEnum(string mode, CategorySuggestionMode expected)
    {
        using var fixture = new KnowledgeToolFixture();
        var deck = mode == "reference" ? " --reference-deck https://archidekt.com/decks/123" : "";
        Assert.Equal(0, await fixture.InvokeAsync($"tool category-suggest --knowledge-source local --card Card --mode {mode}{deck}"));
        Assert.Equal(expected, fixture.Request!.Mode);
        Assert.Equal("Card", fixture.Request.CardName);
        if (mode == "reference")
        {
            Assert.Equal(DeckInputSource.PublicUrl, fixture.Request.ArchidektInputSource);
            Assert.Equal("https://archidekt.com/decks/123", fixture.Request.ArchidektUrl);
        }
    }

    [Fact]
    public async Task CategorySuggest_DefaultModeAll()
    {
        using var fixture = new KnowledgeToolFixture();
        Assert.Equal(0, await fixture.InvokeAsync("tool category-suggest --knowledge-source local --card Card"));
        Assert.Equal(CategorySuggestionMode.All, fixture.Request!.Mode);
    }

    [Theory]
    [InlineData("--mode reference")]
    [InlineData("--mode cached --reference-deck -")]
    [InlineData("--mode all --reference-deck -")]
    [InlineData("--mode tagger --reference-deck -")]
    [InlineData("--reference-deck -")]
    [InlineData("--mode reference --reference-deck missing-deck-file")]
    public async Task CategorySuggest_InvalidReference_Exit4Input(string options)
    {
        using var fixture = new KnowledgeToolFixture();
        Assert.Equal(4, await fixture.InvokeAsync($"tool category-suggest --knowledge-source local --card Card {options}"));
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.Equal("input", json.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Null(fixture.Request);
    }

    [Fact]
    public async Task CategorySuggest_ReferenceStdin_PassesText()
    {
        using var fixture = new KnowledgeToolFixture();
        Assert.Equal(0, await fixture.InvokeAsync("tool category-suggest --knowledge-source local --card Card --mode reference --reference-deck -", "1 Sol Ring"));
        Assert.Equal(DeckInputSource.PasteText, fixture.Request!.ArchidektInputSource);
        Assert.Equal("1 Sol Ring", fixture.Request.ArchidektText);
    }
}
