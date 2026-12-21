using DeckFlow.Core.Bracket;
using DeckFlow.Core.Integration;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Bracket;
using Xunit;

namespace DeckFlow.Web.Tests.Bracket;

public sealed class SpellbookTwoCardCombosTests
{
    [Fact]
    public void Select_KeepsOnlyTwoNamedCardsWithNoTemplateRequirements()
    {
        var expected = new SpellbookCombo(
            ["Thassa's Oracle", "Demonic Consultation"], ["Win the game"], "");
        var result = new CommanderSpellbookResult(
            IncludedCombos:
            [
                new SpellbookCombo(
                    ["Hullbreaker Horror", "Sol Ring"], ["Infinite mana"], "")
                {
                    TemplateRequirements = [new SpellbookTemplateRequirement("Additional permanent", 1)]
                },
                expected,
                new SpellbookCombo(["Card A", "Card B", "Card C"], ["Infinite mana"], ""),
            ],
            AlmostIncludedCombos: []);

        var combos = SpellbookTwoCardCombos.Select(result);

        Assert.NotNull(combos);
        var combo = Assert.Single(combos);
        Assert.Equal(expected.CardNames, combo.CardNames);
        Assert.Equal(expected.Results, combo.Results);
    }

    [Fact]
    public void Select_NullResult_ReturnsNull()
    {
        Assert.Null(SpellbookTwoCardCombos.Select(null));
    }
}
