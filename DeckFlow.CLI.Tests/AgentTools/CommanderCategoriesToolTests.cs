using System.Text.Json;
using DeckFlow.CLI.AgentTools.Commands;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using Xunit;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class CommanderCategoriesToolTests
{
    [Fact]
    public void Map_CommanderCategoryResult_CopiesRowsAndCounts()
    {
        var result = new CommanderCategoryResult("X", [new CategoryKnowledgeRow("Draw", "Card", 4, 7)],
            [new CommanderCategorySummary("Draw", 4, 7, 0.5)], 14,
            new CardDeckTotals(14, new Dictionary<string, int> { ["main"] = 12 }));
        var outcome = CommanderCategoriesTool.Map(result);
        var data = Assert.IsType<CommanderCategoriesData>(outcome.Data);
        Assert.Equal("X", data.CommanderName);
        var row = Assert.Single(data.Rows);
        Assert.Equal(("Draw", "Card", 4, 7), (row.Category, row.CardName, row.Count, row.DeckCount));
        var summary = Assert.Single(data.Summaries);
        Assert.Equal(("Draw", 4, 7, 0.5), (summary.Category, summary.Count, summary.DeckCount, summary.DeckShare));
        Assert.Equal(14, data.HarvestedDeckCount);
        Assert.Equal(14, data.CardDeckTotals.TotalDeckCount);
        Assert.Equal(12, data.CardDeckTotals.BoardDeckCounts["main"]);
        Assert.Null(outcome.Packet);
        Assert.Null(outcome.ErrorMessage);
    }

    [Fact]
    public async Task Map_ZeroRows_OkTrue()
    {
        using var fixture = new KnowledgeToolFixture();
        Assert.Equal(0, await fixture.InvokeAsync("tool commander-categories --knowledge-source local --commander X"));
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(0, json.RootElement.GetProperty("data").GetProperty("rows").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("packet").ValueKind);
    }
}
