using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.CutLab;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Services.Agent;
using DeckFlow.Studio.Shared.Agent;

namespace DeckFlow.Studio.Tests;

/// <summary>Covers rendered deck groups, selection, and availability states.</summary>
public sealed class AgentDeckPanelTests : BunitContext
{
    /// <summary>Checks filtered quantities and the separate proposed additions section.</summary>
    [Fact]
    public void DeckPanel_RolesWithFiltersAndProposal_CountsEachVisibleCardOnce()
    {
        var panel = Render<DeckPanel>(p => p
            .Add(x => x.CardDetailState, AgentCardDetailState.Available)
            .Add(x => x.GroupMode, "Role")
            .Add(x => x.ProposalAdds, [new("Incoming", 3, AgentZone.MainDeck)])
            .Add(x => x.Cards,
            [
                Row("Finder", AgentZone.MainDeck, 2) with { IsProtected = true },
                Row("Fuel", AgentZone.MainDeck, 1),
                Row("Other", AgentZone.MainDeck, 1) with { IsProtected = true }
            ]));

        Assert.Contains("4 of 4 cards", panel.Markup);
        Assert.Equal(new[] { "Proposed additions", "Ramp (4)", "Tutors (4)" },
            panel.FindAll("section[aria-label='Proposed additions'] h3, .deck-group-heading").Select(heading => heading.TextContent.Trim()));
        Assert.Contains("Incoming", panel.Find("section[aria-label='Proposed additions']").TextContent);
        Assert.DoesNotContain("Incoming", string.Join(" ", panel.FindAll(".deck-card-row").Select(row => row.TextContent)));

        panel.Find("input[type=search]").Input("f");
        Assert.Contains("3 of 4 cards", panel.Markup);
        Assert.Equal(new[] { "Ramp (3)", "Tutors (3)" }, GroupTitles(panel));
        panel.Find("select:not([name=deck-group-mode])").Change("Protected");
        Assert.Contains("2 of 4 cards", panel.Markup);
        Assert.Equal(new[] { "Ramp (2)", "Tutors (2)" }, GroupTitles(panel));
        panel.Find("input[type=search]").Input("absent");
        Assert.Contains("No cards match the filter.", panel.Markup);
        Assert.Empty(GroupTitles(panel));
    }

    /// <summary>Checks selection across role copies and refreshed rows sharing the same name.</summary>
    [Fact]
    public void DeckPanel_SelectingOneZoneAndRefreshing_PressesEveryCopyInThatZone()
    {
        var commander = Row("Echo", AgentZone.CommandZone, 1);
        var main = Row("Echo", AgentZone.MainDeck, 1);
        var panel = Render<DeckPanel>(p => p.Add(x => x.CardDetailState, AgentCardDetailState.Available)
            .Add(x => x.GroupMode, "Role").Add(x => x.Cards, [commander, main]));

        Assert.Empty(CommanderList(panel).QuerySelectorAll(".workbench-marker"));
        Assert.Equal(2, panel.FindAll(".workbench-marker").Count(marker => marker.TextContent == "Commander"));
        CommanderList(panel).QuerySelector(".deck-card-button")!.Click();
        Assert.Equal(3, panel.FindAll(".deck-card-button[aria-pressed=true]").Count);
        Assert.Equal(2, panel.FindAll(".deck-card-button[aria-pressed=false]").Count);

        panel.Render(p => p.Add(x => x.Cards,
        [
            commander with { Roles = [.. commander.Roles!] },
            main with { Roles = [.. main.Roles!] }
        ]));

        Assert.Equal(3, panel.FindAll(".deck-card-button[aria-pressed=true]").Count);
        var ramp = Assert.Single(panel.FindAll(".deck-group-heading"), heading => heading.TextContent == "Ramp (2)");
        var mainButton = Assert.Single(ramp.NextElementSibling!.QuerySelectorAll(".deck-card-button[aria-pressed=false]"));
        mainButton.Click();
        Assert.Equal(2, panel.FindAll(".deck-card-button[aria-pressed=true]").Count);
        Assert.Equal("false", CommanderList(panel).QuerySelector(".deck-card-button")?.GetAttribute("aria-pressed"));
    }

    /// <summary>Checks the visible row order before and after a refresh with reordered input.</summary>
    [Fact]
    public void DeckPanel_EqualNamesOnSuccessiveRenders_PreservesZoneAndCardIdOrder()
    {
        var low = Row("Echo", AgentZone.MainDeck, 1) with
        {
            CardId = new Guid("00000000-0000-0000-0000-000000000001")
        };
        var high = low with { CardId = new Guid("00000000-0000-0000-0000-000000000002"), Quantity = 2 };
        var commander = low with { Zone = AgentZone.CommandZone, Quantity = 3 };
        var panel = Render<DeckPanel>(p => p.Add(x => x.CardDetailState, AgentCardDetailState.Available)
            .Add(x => x.GroupMode, "Role").Add(x => x.Cards, [high, commander, low]));

        Assert.Equal(new[] { "3 ×", "1 ×", "2 ×", "3 ×", "1 ×", "2 ×", "3 ×" }, Quantities(panel));
        panel.Render(p => p.Add(x => x.Cards, [commander, low, high]));
        Assert.Equal(new[] { "3 ×", "1 ×", "2 ×", "3 ×", "1 ×", "2 ×", "3 ×" }, Quantities(panel));
    }

    /// <summary>Checks role notes for the available combinations of roles and category data.</summary>
    [Theory]
    [InlineData(true, true, 1)]
    [InlineData(true, false, 2)]
    [InlineData(false, false, 1)]
    public void DeckPanel_RoleAvailability_ShowsOnlyApplicableNotes(bool hasRoles, bool categories, int noteCount)
    {
        var row = Row("Echo", AgentZone.MainDeck, 1);
        var panel = Render<DeckPanel>(p => p.Add(x => x.CardDetailState, AgentCardDetailState.Available)
            .Add(x => x.GroupMode, "Role").Add(x => x.CategoryDataAvailable, categories)
            .Add(x => x.Cards, [hasRoles ? row : row with { Roles = null }]));

        var notes = panel.FindAll(".deck-group-note").Select(note => note.TextContent).ToArray();
        Assert.Equal(noteCount, notes.Length);
        Assert.Equal(hasRoles, notes.Contains("Cards can appear in more than one role, so group counts can add up to more than the deck size."));
        Assert.Equal(hasRoles && !categories, notes.Contains("Roles come from card text only and may be incomplete."));
        Assert.Equal(!hasRoles, notes.Contains("Roles are not available for this run."));
    }

    /// <summary>Checks flat lists and their distinct notes when card details are unavailable.</summary>
    [Theory]
    [InlineData(AgentCardDetailState.NotStored, "This run was created before card details were stored, so the list is not grouped.")]
    [InlineData(AgentCardDetailState.Unreadable, "Card details could not be read, so the list is not grouped.")]
    public void DeckPanel_UnavailableDetails_ShowsFlatCommanderFirstList(AgentCardDetailState detailState, string note)
    {
        var panel = Render<DeckPanel>(p => p.Add(x => x.CardDetailState, detailState)
            .Add(x => x.GroupMode, "Role")
            .Add(x => x.Cards,
            [
                Row("Alpha", AgentZone.MainDeck, 1) with { Categories = ["Added category"] },
                Row("Leader", AgentZone.CommandZone, 1)
            ]));

        Assert.Empty(panel.FindAll("select[name=deck-group-mode], .deck-group-heading"));
        Assert.Equal(note, panel.Find(".deck-group-note").TextContent);
        var list = panel.Find("ul.deck-card-list");
        Assert.Equal(new[] { "1 × Leader", "1 × Alpha" },
            list.QuerySelectorAll("button").Select(button => string.Join(" ",
                button.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))));
        Assert.Equal("Commander", list.QuerySelector(".workbench-marker")?.TextContent);
    }

    /// <summary>Checks empty-deck copy for a run with stored card details.</summary>
    [Theory]
    [InlineData("Type")]
    [InlineData("Role")]
    [InlineData("Categories")]
    public void DeckPanel_EmptyDeck_ShowsEmptyCopy(string mode)
    {
        var panel = Render<DeckPanel>(p => p.Add(x => x.CardDetailState, AgentCardDetailState.Available)
            .Add(x => x.GroupMode, mode));
        Assert.Contains("No cards to display.", panel.Markup);
        Assert.Empty(GroupTitles(panel));
    }

    /// <summary>Checks fallback and restoration of a category choice across decks and filters.</summary>
    [Fact]
    public void DeckPanel_RememberedCategories_UsesWholeDeckAndFallsBackOnlyWhileUnavailable()
    {
        var plain = Row("Alpha", AgentZone.MainDeck, 1);
        var categorized = Row("Beta", AgentZone.MainDeck, 1) with { Categories = ["Elves"] };
        var panel = Render<DeckPanel>(p => p.Add(x => x.CardDetailState, AgentCardDetailState.Available)
            .Add(x => x.GroupMode, "Categories")
            .Add(x => x.Cards, [plain]));
        const string selector = "select[name=deck-group-mode]";
        Assert.Empty(panel.FindAll(selector + " option[value=Categories]"));
        Assert.Equal("Type", Assert.IsAssignableFrom<AngleSharp.Html.Dom.IHtmlSelectElement>(panel.Find(selector)).Value);
        Assert.Equal(new[] { "Creature (1)" }, GroupTitles(panel));

        panel.Render(p => p.Add(x => x.Cards, [plain, categorized]));
        Assert.Equal("Categories", Assert.IsAssignableFrom<AngleSharp.Html.Dom.IHtmlSelectElement>(panel.Find(selector)).Value);
        Assert.Equal("My categories", panel.Find(selector + " option[value=Categories]").TextContent);
        panel.Find("input[type=search]").Input("Alpha");
        Assert.Single(panel.FindAll(selector + " option[value=Categories]"));
        Assert.Equal(new[] { "Uncategorized (1)" }, GroupTitles(panel));
    }

    /// <summary>Checks no-match copy in every grouping mode.</summary>
    [Theory]
    [InlineData("Type")]
    [InlineData("Role")]
    [InlineData("Categories")]
    public void DeckPanel_FilterWithNoMatches_ShowsNoMatchCopy(string mode)
    {
        var panel = Render<DeckPanel>(p => p.Add(x => x.CardDetailState, AgentCardDetailState.Available)
            .Add(x => x.GroupMode, mode)
            .Add(x => x.Cards, [Row("Alpha", AgentZone.MainDeck, 1) with { Categories = ["Elves"] }]));

        panel.Find("input[type=search]").Input("Missing");

        Assert.Contains("No cards match the filter.", panel.Markup);
        Assert.Empty(GroupTitles(panel));
    }

    [Fact]
    public void DeckPanel_ModeChangesToRole_RendersGroupingNotesInPoliteLiveRegion()
    {
        var panel = Render<DeckPanel>(p => p.Add(x => x.CardDetailState, AgentCardDetailState.Available)
            .Add(x => x.GroupMode, "Type")
            .Add(x => x.Cards, [Row("Echo", AgentZone.MainDeck, 1)]));
        Assert.Empty(panel.FindAll(".deck-group-note"));

        panel.Render(p => p.Add(x => x.GroupMode, "Role"));

        Assert.NotEmpty(panel.FindAll(".deck-group-note"));
        Assert.All(panel.FindAll(".deck-group-note"), note =>
            Assert.NotNull(note.Closest("[aria-live='polite']")));
    }

    /// <summary>Checks that imported category and card names render as text.</summary>
    [Fact]
    public void DeckPanel_ImportedMarkupInCategoryAndName_EncodesBothAsText()
    {
        var panel = Render<DeckPanel>(p => p.Add(x => x.CardDetailState, AgentCardDetailState.Available)
            .Add(x => x.GroupMode, "Categories")
            .Add(x => x.Cards, [Row("<img>", AgentZone.MainDeck, 1) with { Categories = ["<script>"] }]));

        Assert.Equal(new[] { "<script> (1)" }, GroupTitles(panel));
        Assert.Contains("<img>", panel.Find(".deck-card-button").TextContent);
        Assert.Empty(panel.FindAll("img, script"));
    }

    /// <summary>Checks visual badges and one spoken name for both faces in each list mode.</summary>
    [Theory]
    [InlineData("Type", AgentCardDetailState.Available, 1)]
    [InlineData("Role", AgentCardDetailState.Available, 2)]
    [InlineData("Categories", AgentCardDetailState.Available, 1)]
    [InlineData("Type", AgentCardDetailState.NotStored, 1)]
    public void ManaCost_SplitCostInEachListMode_RendersHiddenBadgesAndOneAccessibleName(
        string mode, AgentCardDetailState detailState, int expectedRows)
    {
        var panel = Render<DeckPanel>(p => p.Add(x => x.CardDetailState, detailState)
            .Add(x => x.GroupMode, mode)
            .Add(x => x.CategoryDataAvailable, true)
            .Add(x => x.Cards, [Row("Split Card", AgentZone.MainDeck, 1) with
            {
                ManaCost = "{1}{W/U} // {G/P}",
                Categories = ["Favorites"]
            }]));

        var rows = panel.FindAll(".deck-card-row");
        Assert.Equal(expectedRows, rows.Count);
        Assert.All(rows, row =>
        {
            var cost = Assert.Single(row.QuerySelectorAll(".deck-card-cost > [role='img']"));
            Assert.Equal("Mana cost: 1 generic, white or blue, second face: green or 2 life",
                cost.GetAttribute("aria-label"));
            Assert.Equal(new[] { "1", "W/U", "//", "G/P" }, cost.Children.Select(element => element.TextContent));
            Assert.All(cost.Children, element => Assert.Equal("true", element.GetAttribute("aria-hidden")));
            Assert.Equal(3, cost.QuerySelectorAll(".mana-symbol").Length);
            Assert.Single(cost.QuerySelectorAll(".mana-symbol.mana-first-white.mana-second-blue"));
        });
    }

    /// <summary>Checks that empty and unknown costs leave no wrapper or accessible name.</summary>
    [Theory]
    [InlineData("", false)]
    [InlineData("", true)]
    [InlineData("{W}", true)]
    public void ManaCost_EmptyOrUnknownCost_OmitsCost(string value, bool unknown)
    {
        var panel = Render<DeckPanel>(p => p.Add(x => x.Cards, [Row("Card", AgentZone.MainDeck, 1) with
        {
            ManaCost = value,
            ManaCostUnknown = unknown
        }]));

        Assert.Empty(panel.FindAll(".deck-card-cost, .mana-cost"));
    }

    [Fact]
    public void ManaCost_IncompleteToken_ShowsRawTextWithoutEmptyWrapper()
    {
        const string cost = "{W";
        var panel = Render<DeckPanel>(p => p.Add(x => x.Cards,
            [Row("Card", AgentZone.MainDeck, 1) with { ManaCost = cost }]));
        var row = panel.Find(".deck-card-row");

        Assert.Contains(cost, row.TextContent);
        Assert.All(row.QuerySelectorAll(".deck-card-cost, .mana-cost"), wrapper =>
            Assert.False(string.IsNullOrWhiteSpace(wrapper.TextContent)));
    }

    /// <summary>Checks that markup characters in an unknown token only appear as text.</summary>
    [Fact]
    public void ManaCost_MarkupInUnknownToken_EncodesTextAndUsesFixedClasses()
    {
        const string token = "<img src=x onerror=alert(1)>";
        var panel = Render<DeckPanel>(p => p.Add(x => x.Cards, [Row("Card", AgentZone.MainDeck, 1) with
        {
            ManaCost = $"{{{token}}}"
        }]));

        var cost = panel.Find(".deck-card-cost > [role='img']");
        var badge = Assert.Single(cost.Children);
        Assert.Equal(token, badge.TextContent);
        Assert.Equal($"Mana cost: symbol {token}", cost.GetAttribute("aria-label"));
        Assert.Equal(new[] { "mana-first-unknown", "mana-symbol", "mana-symbol-wide" },
            badge.ClassList.OrderBy(value => value, StringComparer.Ordinal));
        Assert.Empty(cost.QuerySelectorAll("img, [style], [onerror]"));
        Assert.False(cost.HasAttribute("style"));
    }

    /// <summary>Checks that owner categories depend on the deck, even if filtering hides categorized cards.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Inspector_FilteredDeck_ShowsCategoryRowOnlyWhenDeckHasCategories(bool categorized)
    {
        var plain = Row("Plain card", AgentZone.MainDeck, 1);
        var other = Row("Other card", AgentZone.MainDeck, 1) with
        {
            Categories = categorized ? ["Utility"] : [" "]
        };
        var panel = Render<DeckPanel>(p => p.Add(x => x.Cards, [plain, other])
            .Add(x => x.CardDetailState, AgentCardDetailState.Available));

        panel.Find("input[type=search]").Input("Plain card");
        var card = Assert.Single(panel.FindAll("button.deck-card-button"), button => button.TextContent.Contains("Plain card"));
        card.Click();

        Assert.Equal("true", panel.Find("button.deck-card-button").GetAttribute("aria-pressed"));
        Assert.Empty(JSInterop.Invocations);
        var labels = panel.FindAll(".card-inspector-values dt");
        if (categorized)
        {
            var categories = Assert.Single(labels, label => label.TextContent == "My categories");
            Assert.Equal("Uncategorized", categories.NextElementSibling!.TextContent);
        }
        else
        {
            Assert.DoesNotContain(labels, label => label.TextContent == "My categories");
        }
    }

    /// <summary>Checks that inspector facts come from the displayed revision regardless of the deck detail state.</summary>
    [Theory]
    [InlineData(AgentCardDetailState.Available)]
    [InlineData(AgentCardDetailState.NotStored)]
    [InlineData(AgentCardDetailState.Unreadable)]
    public void Inspector_CardOnlyInOlderRevision_ShowsItsStoredDetails(AgentCardDetailState detailState)
    {
        var historicalEntry = new AgentRunDeckEntry
        {
            CardId = Guid.Parse("00000000-0000-0000-0000-000000000001"),
            Name = "Earlier card",
            Quantity = 1,
            Zone = AgentZone.MainDeck,
            TypeLine = "Creature — Bird",
            ManaCost = "{W}",
            Roles = [CutLabRoleKeys.Residual],
            Categories = ["Favorites"]
        };
        var details = new Dictionary<Guid, AgentRunDeckEntry>
        {
            [historicalEntry.CardId] = historicalEntry
        };
        var historical = AgentDeckRowMapper.Map([historicalEntry], details, protectedCards: null, requiredCards: null);
        var current = Render<DeckPanel>(p => p.Add(x => x.Cards, [Row("Current card", AgentZone.MainDeck, 1)]));
        var panel = Render<DeckPanel>(p => p.Add(x => x.Cards, historical).Add(x => x.CardDetailState, detailState));

        Assert.DoesNotContain(current.FindAll("button.deck-card-button"), button => button.TextContent.Contains("Earlier card"));
        Assert.Single(panel.FindAll("button.deck-card-button"), button => button.TextContent.Contains("Earlier card")).Click();

        Assert.Equal("Earlier card", panel.Find(".card-inspector-name").TextContent);
        Assert.Equal("Mana cost: white", panel.Find(".card-inspector-values [role=img]").GetAttribute("aria-label"));
        var labels = panel.FindAll(".card-inspector-values dt");
        Assert.Equal("Creature — Bird", Assert.Single(labels, label => label.TextContent == "Type").NextElementSibling!.TextContent);
        Assert.Equal("Other", Assert.Single(labels, label => label.TextContent == "Roles").NextElementSibling!.TextContent);
        Assert.Equal("Favorites", Assert.Single(labels, label => label.TextContent == "My categories").NextElementSibling!.TextContent);
    }

    [Fact]
    public void Inspector_SelectedCardLeavesDeck_ShowsSelectionPrompt()
    {
        var selected = Row("Selected card", AgentZone.MainDeck, 1);
        var remaining = Row("Remaining card", AgentZone.MainDeck, 1);
        var panel = Render<DeckPanel>(p => p.Add(x => x.Cards, [selected, remaining]));
        Assert.Single(panel.FindAll("button.deck-card-button"),
            button => button.TextContent.Contains(selected.Name)).Click();
        Assert.Equal(selected.Name, panel.Find(".card-inspector-name").TextContent);

        panel.Render(p => p.Add(x => x.Cards, [remaining]));

        Assert.Contains("Select a card to inspect it.", panel.Markup);
        Assert.Empty(panel.FindAll(".card-inspector-name"));
        Assert.Equal("false", panel.Find("button.deck-card-button").GetAttribute("aria-pressed"));
    }

    private static AngleSharp.Dom.IElement CommanderList(IRenderedComponent<DeckPanel> panel) =>
        Assert.Single(panel.FindAll(".deck-group-heading"), heading => heading.TextContent == "Commander (1)")
            .NextElementSibling!;

    private static string[] Quantities(IRenderedComponent<DeckPanel> panel) =>
        panel.FindAll(".deck-card-quantity").Select(quantity => quantity.TextContent.Trim()).ToArray();

    private static string[] GroupTitles(IRenderedComponent<DeckPanel> panel) =>
        panel.FindAll(".deck-group-heading").Select(heading => heading.TextContent.Trim()).ToArray();

    private static AgentDeckCardRow Row(string name, AgentZone zone, int quantity) =>
        new(name, quantity, zone, "Creature", "", false, false, false)
        {
            Roles = [CutLabRoleKeys.Ramp, CutLabRoleKeys.Tutor]
        };
}
