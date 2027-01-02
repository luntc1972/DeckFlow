using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishMagecraftRuleTests
{
    private const string DrawLine = "Magecraft — Whenever you cast or copy an instant or sorcery spell, draw a card.";
    private const string TreasureLine = "Magecraft — Whenever you cast or copy an instant or sorcery spell, create a Treasure token.";
    private static readonly GoldfishCard Instant = Spell("Test instant", 0) with { Types = CardType.Instant };
    private static readonly GoldfishCard Sorcery = Spell("Test sorcery", 0) with { Types = CardType.Sorcery };

    [Fact]
    public void Cast_LocalRuleWithoutRal_OnlyOwnInstantsAndSorceriesTrigger()
    {
        var rules = LocalRules($$"""
            {"card":"Apprentice","note":"Draw twice.","rules":[{"line":"{{DrawLine}}","when":"castOrCopyInstantOrSorcery",
              "do":[{"action":"draw","count":2,"choice":"required"}]}]}
            """);
        var apprentice = Read("Apprentice", "Wizard", DrawLine, rules);
        var artifact = Spell("Test artifact", 0) with { Types = CardType.Artifact, IsPermanent = true };
        var (owner, rival) = Open([apprentice, artifact, Instant, Sorcery]);
        Deploy(owner, 1);
        int hand = owner.Hand.Count;
        Assert.True(rival.Cast(1));
        Assert.Equal(hand, owner.Hand.Count);
        Assert.True(owner.Cast(2));
        Assert.Equal(hand - 1, owner.Hand.Count);
        Assert.True(owner.Cast(3));
        Assert.True(owner.Cast(4));
        Assert.Equal(hand + 1, owner.Hand.Count);
    }

    [Fact]
    public void Cast_LocalOverrideDeclinesDraw_OtherListenersStillTrigger()
    {
        var rules = LocalRules($$"""
            {"card":"Archmage Emeritus","note":"Skip this trigger.","rules":[{"line":"{{DrawLine}}","when":"castOrCopyInstantOrSorcery",
              "do":[{"action":"draw","count":1,"choice":"decline"}]}]}
            """);
        var (owner, _) = Open([Read("Archmage Emeritus", "Wizard", DrawLine, rules),
            Read("Storm-Kiln Artist", "Shaman", TreasureLine, rules), Instant]);
        Deploy(owner, 1);
        Deploy(owner, 2);
        int hand = owner.Hand.Count;
        Assert.True(owner.Cast(3));
        Assert.Equal(hand - 1, owner.Hand.Count);
        Assert.Equal(1, owner.TokenCount(GoldfishTokenType.Treasure));
    }

    [Fact]
    public void Cast_PrintedMagecraft_UsesCastAndCopyMultipliersOnce()
    {
        var archmage = Read("Archmage Emeritus", "Human Wizard", DrawLine);
        var artist = Read("Storm-Kiln Artist", "Dwarf Shaman",
            "This creature gets +1/+0 for each artifact you control.\n" + TreasureLine);
        Assert.Single(archmage.Rules);
        Assert.Equal(2, artist.Rules.Count);
        var (owner, _) = Open([archmage, artist, GoldfishMagecraftEngineTests.ReadProdigy(),
            GoldfishMagecraftEngineTests.ReadDuality(), Instant with { Name = "Galvanic Iteration" }, Sorcery]);
        for (int id = 1; id <= 4; id++)
        {
            Deploy(owner, id);
        }
        int hand = owner.Hand.Count;
        Assert.True(owner.Cast(5));
        Assert.True(owner.Cast(6));
        Assert.Equal(2, owner.SpellsCastThisTurn);
        Assert.Equal(9, owner.TokenCount(GoldfishTokenType.Treasure));
        Assert.Equal(hand + 7, owner.Hand.Count);
    }

    [Fact]
    public void Cast_DisabledBundledRules_NoNativeFallback()
    {
        var rules = LocalRules("""{"card":"Archmage Emeritus","enabled":false}""",
            """{"card":"Storm-Kiln Artist","enabled":false}""");
        var (owner, _) = Open([Read("Archmage Emeritus", "Wizard", DrawLine, rules),
            Read("Storm-Kiln Artist", "Shaman", TreasureLine, rules), Instant]);
        Deploy(owner, 1);
        Deploy(owner, 2);
        int hand = owner.Hand.Count;
        Assert.True(owner.Cast(3));
        Assert.Equal(hand - 1, owner.Hand.Count);
        Assert.Equal(0, owner.TokenCount(GoldfishTokenType.Treasure));
    }

    internal static GoldfishCardRules LocalRules(params string[] files)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            for (int i = 0; i < files.Length; i++)
            {
                File.WriteAllText(Path.Combine(folder.FullName, $"{i}.json"), files[i]);
            }
            return GoldfishCardRules.Load(folder.FullName);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void Power_StormKilnArtist_CountsArtifactsAsTreasuresComeAndGo()
    {
        var artist = Read("Storm-Kiln Artist", "Dwarf Shaman",
            "This creature gets +1/+0 for each artifact you control.\n" + TreasureLine);
        var (owner, _) = Open([artist, Instant]);
        Deploy(owner, 1);
        var source = Assert.Single(owner.Board);
        int start = GoldfishEffects.Power(owner, source);
        int toughness = GoldfishEffects.Toughness(owner, source);

        Assert.True(owner.Cast(2));
        Assert.Equal(start + 1, GoldfishEffects.Power(owner, source));
        Assert.Equal(toughness, GoldfishEffects.Toughness(owner, source));
        Assert.True(owner.TrySacrificeTokens(GoldfishTokenType.Treasure, 1));
        Assert.Equal(start, GoldfishEffects.Power(owner, source));
    }

    [Fact]
    public void Power_UthrosResearchCraft_RequiresThePrintedChargeTier()
    {
        const string text = "Station\n3+ | Whenever you cast an artifact spell, draw a card. Put a charge counter on this Spacecraft."
            + "\n12+ | Flying\nThis Spacecraft gets +1/+0 for each artifact you control.";
        var craft = Read("Uthros Research Craft", "", text, type: "Artifact — Spacecraft");
        Assert.Equal(12, Assert.Single(craft.Rules, rule => rule.When == GoldfishRuleEvent.Continuous).MinimumCharge);
        var (owner, _) = Open([craft]);
        Deploy(owner, 1);
        var ship = Assert.Single(owner.Board);
        ship.Charge = 11;
        owner.MakeTokens(GoldfishTokenType.Food, 1);
        Assert.Equal(ship.Power, GoldfishEffects.Power(owner, ship));
        ship.Charge = 12;
        Assert.Equal(ship.Power + 2, GoldfishEffects.Power(owner, ship));
    }

    private static GoldfishCard Read(string name, string subtype, string text, GoldfishCardRules? rules = null, string? type = null)
    {
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = Card(name, type ?? "Creature — " + subtype, text, "{R}", 1)
                with { Power = "2", Toughness = "2" }, Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return deck.Library.Single(card => card.Name == name);
    }

    private static (GoldfishPlayer Owner, GoldfishPlayer Rival) Open(GoldfishCard[] cards)
    {
        var decks = Create();
        decks[2] = Deck([Blank], cards);
        decks[0] = Deck([Blank], [Instant]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var owner = game.Seats[2].Player;
        var rival = game.Seats[0].Player;
        owner.Open();
        rival.Open();
        return (owner, rival);
    }

    private static void Deploy(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        player.Resolve(id);
    }
}
