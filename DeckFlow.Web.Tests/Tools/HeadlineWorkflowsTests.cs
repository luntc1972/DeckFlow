using DeckFlow.Web.Services.Tools;
using Xunit;

namespace DeckFlow.Web.Tests.Tools;

/// <summary>Verifies the headline rotation against the tool registry.</summary>
public sealed class HeadlineWorkflowsTests
{
    private static readonly string[] ExpectedOrder =
        ["deck-analysis", "cut-lab", "manabase", "bracket", "deck-history"];

    /// <summary>Checks the configured order and confirms that every key exists in the registry.</summary>
    [Fact]
    public void Visible_ReturnsAllConfiguredRegistryToolsInOrder()
    {
        Assert.Equal(ExpectedOrder, Visible().Select(workflow => workflow.Tool.Key));
    }

    /// <summary>Checks that filtering a tool preserves the order of the remaining headlines.</summary>
    [Theory]
    [InlineData("manabase")]
    [InlineData("deck-analysis")]
    public void Visible_SkipsHiddenTools(string hidden)
    {
        Assert.Equal(ExpectedOrder.Where(key => key != hidden), Visible(hidden).Select(workflow => workflow.Tool.Key));
    }

    /// <summary>Checks that no headlines are returned without visible sections.</summary>
    [Fact]
    public void Visible_ReturnsEmptyForEmptyInput()
    {
        Assert.Empty(HeadlineWorkflows.Visible([]));
    }

    /// <summary>Checks that alternate descriptions fit within the Deck Analysis length.</summary>
    [Fact]
    public void Visible_DescriptionsAreNoLongerThanDeckAnalysis()
    {
        var workflows = Visible();
        var deckAnalysis = Assert.Single(workflows, workflow => workflow.Tool.Key == "deck-analysis");
        Assert.Equal("Five-step external-AI workflow: load your deck, pick your questions, and get back a structured review — one paste, one round-trip.", deckAnalysis.Description);
        Assert.All(workflows, workflow => Assert.True(workflow.Description.Length <= deckAnalysis.Description.Length));
    }

    private static IReadOnlyList<HeadlineWorkflow> Visible(string? hidden = null)
    {
        var sections = new ToolRegistry().All
            .Where(tool => tool.Key != hidden)
            .GroupBy(tool => tool.Section)
            .Select(group => new ToolSection { Section = group.Key, Tools = group.ToArray() })
            .ToArray();
        return HeadlineWorkflows.Visible(sections);
    }
}
