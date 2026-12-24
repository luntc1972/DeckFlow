using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.CutLab;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Shared.Agent;

namespace DeckFlow.Studio.Tests;

/// <summary>Covers stored card facts and missing values in the card inspector.</summary>
public sealed class AgentCardInspectorTests : BunitContext
{
    /// <summary>Checks row order, encoded text, role labels, and spoken mana.</summary>
    [Fact]
    public void Inspector_StoredFacts_RendersRowsInOrder()
    {
        var card = new AgentDeckCardRow("<strong>Split card</strong>", 2, AgentZone.MainDeck, "Creature",
            "{2}{W/U} // {G}", true, true, false)
        {
            TypeLine = "Creature — Bird // <em>Sorcery</em>",
            Roles = [CutLabRoleKeys.Residual, CutLabRoleKeys.Tutor, CutLabRoleKeys.Ramp],
            Categories = ["Utility", "<i>Favorites</i>"]
        };
        var inspector = Render<CardInspector>(p => p.Add(x => x.Card, card).Add(x => x.HasOwnerCategories, true));

        Assert.Equal(card.Name, inspector.Find(".card-inspector-name").TextContent);
        Assert.Equal(new[] { "Zone", "Quantity", "Type", "Mana cost", "Roles", "My categories", "Protection", "Package membership" },
            inspector.FindAll(".card-inspector-values dt").Select(label => label.TextContent));
        Assert.Equal("Main deck", Value(inspector, "Zone"));
        Assert.Equal("2", Value(inspector, "Quantity"));
        Assert.Equal(card.TypeLine, Value(inspector, "Type"));
        Assert.Equal("Mana cost: 2 generic, white or blue, second face: green",
            inspector.Find(".card-inspector-values [role=img]").GetAttribute("aria-label"));
        Assert.Equal(new[] { "2", "W/U", "G" },
            inspector.FindAll(".mana-symbol").Select(badge => badge.TextContent));
        Assert.Equal("Ramp, Tutors, Other", Value(inspector, "Roles"));
        Assert.Equal("Utility, <i>Favorites</i>", Value(inspector, "My categories"));
        Assert.Equal("Protected", Value(inspector, "Protection"));
        Assert.Equal("Required package", Value(inspector, "Package membership"));
        Assert.Empty(inspector.FindAll("strong, em, i"));
    }

    /// <summary>Checks that each row handles missing data independently.</summary>
    [Theory]
    [InlineData(true, "Not available")]
    [InlineData(false, "No mana cost")]
    public void Inspector_MissingFacts_ShowsRowSpecificCopy(bool unknownCost, string expectedCost)
    {
        var card = new AgentDeckCardRow("Card", 1, AgentZone.MainDeck, "Creature", "", null, null, false)
        {
            TypeLine = unknownCost ? null : " ",
            ManaCostUnknown = unknownCost,
            Roles = unknownCost ? null : [],
            Categories = unknownCost ? null : []
        };
        var inspector = Render<CardInspector>(p => p.Add(x => x.Card, card).Add(x => x.HasOwnerCategories, true));

        Assert.Equal("Not available", Value(inspector, "Type"));
        Assert.Equal(expectedCost, Value(inspector, "Mana cost"));
        Assert.Equal("Not available", Value(inspector, "Roles"));
        Assert.Equal("Uncategorized", Value(inspector, "My categories"));
        Assert.Empty(inspector.FindAll("[role=img]"));
    }

    /// <summary>Checks the prompt before a card is selected.</summary>
    [Fact]
    public void Inspector_NothingSelected_ShowsSelectionPrompt()
    {
        var inspector = Render<CardInspector>();

        Assert.Equal("Select a card to inspect it.", inspector.Find("p").TextContent);
        Assert.Empty(inspector.FindAll("dl"));
    }

    [Fact]
    public void Inspector_IncompleteManaToken_ShowsRawCost()
    {
        const string cost = "{W";
        var card = new AgentDeckCardRow("Card", 1, AgentZone.MainDeck, "Creature", cost, false, false, false);
        var inspector = Render<CardInspector>(p => p.Add(x => x.Card, card));

        Assert.Equal(cost, Value(inspector, "Mana cost"));
    }

    [Fact]
    public void Inspector_CategoriesDifferOnlyByCase_ShowsEachCategoryOnce()
    {
        var card = new AgentDeckCardRow("Card", 1, AgentZone.MainDeck, "Creature", "", false, false, false)
        {
            Categories = ["Elves", "ELVES", "Utility"]
        };
        var inspector = Render<CardInspector>(p => p.Add(x => x.Card, card).Add(x => x.HasOwnerCategories, true));

        Assert.Equal(new[] { "Elves", "Utility" }, Value(inspector, "My categories").Split(", "),
            StringComparer.OrdinalIgnoreCase);
    }

    private static string Value(IRenderedComponent<CardInspector> inspector, string label) =>
        Assert.Single(inspector.FindAll(".card-inspector-values dt"), term => term.TextContent == label)
            .NextElementSibling!.TextContent.Trim();
}
