using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.Goldfish;
using Xunit;

namespace DeckFlow.Web.Tests.Services;

/// <summary>Tests the simulator's combo eligibility and skip reasons.</summary>
public sealed class GoldfishComboBuilderTests
{
    [Fact]
    public void Build_KeepsComboOnlyWhenEveryPieceIsInTheDeck()
    {
        var (combos, skipped) = Build(
            new SpellbookCombo(["A", "B"], ["Win the game"], ""),
            new SpellbookCombo(["A", "C"], ["Win the game"], ""));

        Assert.Equal(new[] { "A", "B" }, Assert.Single(combos).CardNames);
        Assert.Equal("a piece is not in the deck", Assert.Single(skipped).Reason);
    }

    [Fact]
    public void Build_KeepsTheExistingSkipReasons()
    {
        var (_, skipped) = Build(
            new SpellbookCombo(["A"], ["Win the game"], "") { TemplateRequirements = [new(null, 1)] },
            new SpellbookCombo(["A", "B", "C", "D", "E"], ["Win the game"], ""),
            new SpellbookCombo(["A", "C"], ["Win the game"], ""));

        Assert.Equal(new[] { "needs a card that is not named", "more than four cards", "a piece is not in the deck" },
            skipped.Select(combo => combo.Reason));
        Assert.All(skipped, combo => Assert.False(combo.NoSupportedPayoff));
    }

    [Fact]
    public void Build_MarksBothNoPayoffReasonsAndNoOthers()
    {
        var (combos, skipped) = Build(
            new SpellbookCombo(["A"], ["Infinite mana"], ""),
            new SpellbookCombo(["B"], ["Infinite creature LTB"], ""),
            new SpellbookCombo(["A", "C"], ["Infinite mana"], ""),
            new SpellbookCombo(["A", "B"], ["Win the game"], ""));

        Assert.Single(combos);
        Assert.Collection(skipped,
            combo =>
            {
                Assert.Equal("no payoff in the deck for infinite mana", combo.Reason);
                Assert.True(combo.NoSupportedPayoff);
            },
            combo =>
            {
                Assert.Equal("the result is not one the simulator can win with", combo.Reason);
                Assert.True(combo.NoSupportedPayoff);
            },
            combo => Assert.False(combo.NoSupportedPayoff));
    }

    [Fact]
    public void Build_FlagsFivePieceComboOnlyWhenEveryPieceIsInTheDeck()
    {
        string[] names = ["A", "B", "C", "D", "E"];
        var index = new ScryfallCardNameIndex();
        foreach (var name in names)
        {
            index.Add(new ScryfallCardData { Name = name });
        }

        var result = new CommanderSpellbookResult([new SpellbookCombo(names, ["Win the game"], "")], []);
        var cards = names.Select(name => new GoldfishCard { Name = name }).ToArray();

        Assert.True(Assert.Single(GoldfishComboBuilder.Build(result, cards, index).Skipped).NoSupportedPayoff);
        Assert.False(Assert.Single(GoldfishComboBuilder.Build(result, cards[..^1], index).Skipped).NoSupportedPayoff);
    }

    private static (IReadOnlyList<GoldfishCombo> Combos, IReadOnlyList<GoldfishSkippedCombo> Skipped) Build(
        params SpellbookCombo[] included)
    {
        var index = new ScryfallCardNameIndex();
        foreach (var name in new[] { "A", "B", "C" })
        {
            index.Add(new ScryfallCardData { Name = name });
        }

        return GoldfishComboBuilder.Build(new CommanderSpellbookResult(included, []),
            [new GoldfishCard { Name = "A" }, new GoldfishCard { Name = "B" }], index);
    }
}
