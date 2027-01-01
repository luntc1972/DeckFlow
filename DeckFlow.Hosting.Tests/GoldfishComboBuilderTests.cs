using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Hosting.Tests;

/// <summary>Catalog filtering for verified table engine payoffs.</summary>
public sealed class GoldfishComboBuilderTests
{
    /// <summary>Took's draw loop requires a specific converter and stays on the bounded table path.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Build_MatchedTookVending_RequiresVerifiedConverter(bool hasAltar)
    {
        GoldfishCard took = new()
        {
            Name = "Peregrin Took",
            IsCreature = true,
            OracleText = "If one or more tokens would be created under your control, those tokens plus an additional Food token are created instead.\n"
                + "Sacrifice three Foods: Draw a card.",
        };
        GoldfishCard vending = new()
        {
            Name = "Nuka-Cola Vending Machine",
            Types = CardType.Artifact,
            OracleText = "Whenever you sacrifice a Food, create a tapped Treasure token.",
        };
        GoldfishCard[] cards = hasAltar
            ? [took, vending, new GoldfishCard
            {
                Name = "Altar of the Brood",
                Types = CardType.Artifact,
                OracleText = "Whenever another permanent you control enters, each opponent mills a card.",
            }]
            : [took, vending];
        var index = new ScryfallCardNameIndex();
        foreach (GoldfishCard card in cards)
        {
            index.Add(new ScryfallCardData { Name = card.Name });
        }

        var entry = new SpellbookCombo([took.Name, vending.Name], ["Near-infinite card draw"], "");
        var (combos, skipped) = GoldfishComboBuilder.Build(new CommanderSpellbookResult([entry], []), cards, index, table: true);

        if (hasAltar)
        {
            Assert.False(Assert.Single(combos).Results.HasFlag(GoldfishComboResult.Win));
            Assert.Empty(skipped);
        }
        else
        {
            Assert.Single(skipped);
            Assert.Empty(combos);
        }
    }

    /// <summary>An artifact resource loop is retained only with a supported converter in the deck.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Build_MatchedLonisExtruder_RetainsWithVerifiedConverter(bool hasAltar)
    {
        GoldfishCard lonis = new()
        {
            Name = "Lonis, Genetics Expert",
            IsCreature = true,
            OracleText = "Whenever one or more +1/+1 counters are put on Lonis, investigate that many times.\n"
                + "Whenever you sacrifice a Clue, put a +1/+1 counter on another target creature you control.",
        };
        GoldfishCard extruder = new()
        {
            Name = "Extruder",
            IsCreature = true,
            Types = CardType.Artifact | CardType.Creature,
            OracleText = "Sacrifice an artifact: Put a +1/+1 counter on target creature.",
        };
        var cardNames = new[] { lonis.Name, extruder.Name };
        GoldfishCard[] cards = hasAltar
            ? [lonis, extruder, new GoldfishCard
            {
                Name = "Altar of the Brood",
                Types = CardType.Artifact,
                OracleText = "Whenever another permanent you control enters, each opponent mills a card.",
            }]
            : [lonis, extruder];
        var index = new ScryfallCardNameIndex();
        foreach (GoldfishCard card in cards)
        {
            index.Add(new ScryfallCardData { Name = card.Name });
        }

        var catalog = new CommanderSpellbookResult([new SpellbookCombo(cardNames, ["Infinite +1/+1 counters"], "")], []);
        var (combos, skipped) = GoldfishComboBuilder.Build(catalog, cards, index, table: true);

        if (hasAltar)
        {
            Assert.False(Assert.Single(combos).Results.HasFlag(GoldfishComboResult.Win));
            Assert.Empty(skipped);
        }
        else
        {
            Assert.Single(skipped);
            Assert.Empty(combos);
        }
    }
}
