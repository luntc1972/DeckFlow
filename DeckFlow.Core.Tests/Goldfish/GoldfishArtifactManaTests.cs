using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishArtifactManaTests
{
    private const string Red = "Tap an untapped artifact you control: Add {R}.";
    private const string Blue = "Tap an untapped artifact you control: Add {U}.";
    private const string Maker = "Workshop Keeper";
    private const string Urza = "Urza, Lord High Artificer";
    private const string Construct = "When Urza enters, create a 0/0 colorless Construct artifact creature token with \"This token gets +1/+1 for each artifact you control.\"";
    private const string Play = "{5}: Shuffle your library, then exile the top card. Until end of turn, you may play that card without paying its mana cost.";

    private static Cost Colors(params ManaColor[] colors) =>
        new() { Symbols = colors.Select(color => new Symbol(color, 0)).ToArray() };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Resolve_PrintedUrza_EnabledRuleCreatesConstructAndGrantsMana(bool disabled)
    {
        var rules = disabled ? LocalRules("""{"card":"Urza, Lord High Artificer","enabled":false}""") : GoldfishCardRules.Default;
        var player = Open(rules, Read(Urza, $"{Construct}\n{Blue}\n{Play}", rules));
        Assert.Equal(disabled ? 1 : 2, player.Board.Count);
        player.MakeTokens(GoldfishTokenType.Food, 1);
        Assert.Equal(!disabled, player.Mana.Pay(Colors(ManaColor.Blue)));
        Assert.Equal(!disabled, player.Card(1).SimulationNote is not null);
    }

    [Fact]
    public void Pay_GrantFromDifferentName_UsesFreshCreatureOnceAndRespectsReservation()
    {
        var rules = LocalRules(Rule());
        var piece = Profile(Card("Clockwork", "Artifact Creature", "", "{1}", 1)).Library.Single(card => card.Name == "Clockwork");
        var player = Open(rules, Read(Maker, Red, rules), piece);
        Assert.True(player.Hand.Remove(2));
        var creature = new GoldfishPlayer.Permanent(piece, 2, player.Driver.Turn, false, false, 1);
        player.Board.Add(creature);
        Assert.False(player.Mana.Pay(Colors(ManaColor.Red), reserved: new GoldfishMana.ReservedPermanents(creature)));
        Assert.False(player.Mana.Pay(Colors(ManaColor.Blue)));
        Assert.False(player.Mana.Pay(Colors(ManaColor.Red, ManaColor.Red)));
        Assert.False(creature.Tapped);
        Assert.True(player.Mana.Pay(Colors(ManaColor.Red)));
        Assert.True(creature.Tapped);
        Assert.False(player.Mana.Pay(Colors(ManaColor.Red)));
    }

    [Theory]
    [InlineData(ManaColor.Red, true)]
    [InlineData(ManaColor.Green, false)]
    public void Pay_TreasureWithGrant_PreservesTokenOnlyForGrantedColor(ManaColor color, bool stays)
    {
        var rules = LocalRules(Rule());
        var player = Open(rules, Read(Maker, Red, rules));
        player.MakeTokens(GoldfishTokenType.Treasure, 1);
        Assert.False(player.Mana.Pay(Colors(ManaColor.Red, ManaColor.Green)));
        Assert.True(player.Mana.Pay(Colors(color)));
        Assert.Equal(stays, player.Board.Any(p => p.ResourceToken == GoldfishTokenType.Treasure && p.Tapped));
        Assert.False(player.Mana.Pay(Colors(ManaColor.Red)));
    }

    [Fact]
    public void Pay_ArtifactWithSacrificeAbility_UsesIndependentGrantedMode()
    {
        var rules = LocalRules(Rule());
        var petal = Profile(Card("Sacrificial shard", "Artifact", "", "{1}", 1)).Library.Single(card => card.Name == "Sacrificial shard") with { SacrificeMana = new Mana(ManaColor.Red, 1) };
        var player = Open(rules, Read(Maker, Red, rules), petal);
        Assert.True(player.Hand.Remove(2));
        var source = new GoldfishPlayer.Permanent(petal, 2, -1, false, false, 0);
        player.Board.Add(source);
        Assert.True(player.Mana.Pay(Colors(ManaColor.Red)));
        Assert.Contains(source, player.Board);
        Assert.True(source.Tapped);
    }

    [Theory]
    [InlineData(Blue, true)]
    [InlineData(Red, false)]
    [InlineData(Blue + " Activate only once each turn.", false)]
    public void Pay_OtherCard_InheritsOnlyExactSharedTemplate(string printed, bool active)
    {
        var rules = LocalRules(Rule());
        var player = Open(rules, Read("Visiting Artificer", printed, rules));
        Assert.Single(player.Board);
        player.MakeTokens(GoldfishTokenType.Food, 1);
        Assert.False(player.Mana.Pay(Colors(ManaColor.Red)));
        Assert.Equal(active, player.Mana.Pay(Colors(ManaColor.Blue)));
    }

    [Theory]
    [InlineData("blue", Red, false)]
    [InlineData("red", Red, true)]
    [InlineData("red", "Tap two untapped artifacts you control: Add {R}.", false)]
    [InlineData("red", "Tap an untapped artifact you control: Add {R}{R}.", false)]
    [InlineData("red", "Tap an untapped artifact you control: Add {R}. Draw a card.", false)]
    public void Load_InvalidGrant_RejectsDefinition(string color, string line, bool shared) =>
        Assert.Throws<InvalidDataException>(() => LocalRules(Rule(color, line, shared)));

    [Theory]
    [InlineData(Blue, "Creature")]
    [InlineData(Red + "\n" + Red, "Creature")]
    [InlineData(Red, "Instant")]
    public void Bind_StaleOrAmbiguousGrant_RejectsLocalRule(string oracle, string type) =>
        Assert.Throws<InvalidDataException>(() => Read(Maker, oracle, LocalRules(Rule()), type));

    [Theory]
    [InlineData(8)]
    [InlineData(14)]
    public void Pay_RepeatedArtifacts_UsesThreeGrantsAndKeepsOnlyGreenSourceNative(int sources)
    {
        var rules = LocalRules(Rule());
        var rock = Blank with
        {
            Name = "Workshop Rock",
            Types = CardType.Artifact,
            IsPermanent = true,
            PermanentMana = new Mana(ManaColor.Colorless, 2),
        };
        var green = rock with { Name = "Forest Rock", PermanentMana = new Mana(ManaColor.Green, 2) };
        var player = Open(rules, [Read(Maker, Red, rules), green, .. Enumerable.Repeat(rock, sources - 1)]);
        player.Draw(sources - 6);
        for (int id = 2; id <= sources + 1; id++)
        {
            Deploy(player, id);
        }
        Assert.True(player.Mana.Pay(Colors(ManaColor.Green, ManaColor.Red, ManaColor.Red, ManaColor.Red)));
        Assert.True(player.Board.Single(piece => piece.Id == 2).Tapped);
        Assert.Equal(4, player.Board.Count(piece => piece.Tapped));
    }

    [Fact]
    public void Pay_InterleavedEquivalentSources_FindsThreeGrantsWithoutSpendingOnForecast()
    {
        var rules = LocalRules(Rule());
        var rock = Blank with
        {
            Name = "Workshop Rock",
            Types = CardType.Artifact,
            IsPermanent = true,
            PermanentMana = new Mana(ManaColor.Colorless, 2),
        };
        var green = rock with { Name = "Forest Rock", PermanentMana = new Mana(ManaColor.Green, 2) };
        var player = Open(rules, [Read(Maker, Red, rules), .. Enumerable.Repeat(new[] { rock, green }, 6).SelectMany(pair => pair)]);
        player.Draw(6);
        for (int id = 2; id <= 13; id++)
        {
            Deploy(player, id);
        }
        var cost = Colors(ManaColor.Red, ManaColor.Red, ManaColor.Red);
        Assert.True(player.Mana.Pay(cost, spend: false));
        Assert.All(player.Board, source => Assert.False(source.Tapped));
        Assert.True(player.Mana.Pay(cost));
        Assert.Equal(3, player.Board.Count(source => source.Tapped));
    }

    [Fact]
    public void Pay_TwoManaRocks_UsesTwoAlternativeGrantsAndKeepsNativeOptionsOnRefusal()
    {
        var rules = LocalRules(Rule());
        var rock = Profile(Card("Workshop Rock", "Artifact", "{T}: Add {C}{C}.", "{2}", 2) with { ProducedMana = ["C"] }).Library.Single(card => card.Name == "Workshop Rock");
        var player = Open(rules, Read(Maker, Red, rules), rock, rock);
        var first = Deploy(player, 2);
        var second = Deploy(player, 3);
        Assert.False(player.Mana.Pay(Colors(ManaColor.Red, ManaColor.Red, ManaColor.Colorless)));
        Assert.False(first.Tapped);
        Assert.False(second.Tapped);
        Assert.True(player.Mana.Pay(new Cost { Generic = 4 }, spend: false));
        Assert.True(player.Mana.Pay(Colors(ManaColor.Red), reserve: Colors(ManaColor.Red)));
        Assert.True(player.Mana.Pay(Colors(ManaColor.Red)));
        Assert.True(first.Tapped);
        Assert.True(second.Tapped);
        Assert.Equal(0, player.Mana.Available);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Pay_GrantorSacrificed_ReserveOnlyKeepsLiveAbilities(bool backup, bool printed)
    {
        var rules = LocalRules(Rule());
        var grantor = Read(Maker, Red, rules, "Creature");
        var rock = Profile(Card("Workshop Rock", "Artifact", "", "{2}", 2)).Library.Single(card => card.Name == "Workshop Rock") with
        {
            PermanentMana = printed ? new Mana(ManaColor.Green, 1) : default,
        };
        var swamp = Land with { Name = "Swamp", LandMana = new Mana(ManaColor.Black, 1) };
        var player = Open(rules, grantor, rock, swamp, grantor);
        var sacrifice = Assert.Single(player.Board);
        var source = Deploy(player, 2);
        Deploy(player, 3);
        if (backup)
        {
            Deploy(player, 4);
        }

        Assert.Equal(backup, player.Mana.Pay(Colors(ManaColor.Black), spend: false, reserve: Colors(ManaColor.Red), sacrifice: sacrifice));
        Assert.Equal(printed, player.Mana.Pay(Colors(ManaColor.Black), spend: false, reserve: Colors(ManaColor.Green), sacrifice: sacrifice));
        // Mana can still be obtained from the grant before the additional sacrifice.
        Assert.True(player.Mana.Pay(Colors(ManaColor.Red), sacrifice: sacrifice));
        Assert.True(source.Tapped);
    }

    [Theory]
    [InlineData("Mox Amber", "{T}: Add one mana of any color among legendary creatures and planeswalkers you control.")]
    [InlineData("Mox Opal", "Metalcraft — {T}: Add one mana of any color. Activate only if you control three or more artifacts.")]
    public void Pay_ConditionLost_RetainsOnlyTheGrantedNonblueColor(string name, string line)
    {
        var rules = LocalRules(Rule());
        var source = Read(name, line, rules, "Legendary Artifact");
        var victim = Blank with
        {
            Name = "Green Legend",
            Types = CardType.Creature | CardType.Artifact,
            IsCreature = true,
            IsPermanent = true,
            IsLegendary = true,
            PermanentColors = ManaColor.Green,
        };
        var swamp = Land with { Name = "Swamp", LandMana = new Mana(ManaColor.Black, 1) };
        var player = Open(rules, Read(Maker, Red, rules, "Creature"), swamp, source, victim, Blank with { Types = CardType.Artifact });
        Deploy(player, 2);
        Deploy(player, 3);
        var sacrifice = Deploy(player, 4);
        player.Tap(Deploy(player, 5));
        Assert.True(player.Mana.Pay(Colors(ManaColor.Black), spend: false, reserve: Colors(ManaColor.Red), sacrifice: sacrifice));
        Assert.False(player.Mana.Pay(Colors(ManaColor.Black), spend: false, reserve: Colors(ManaColor.Blue), sacrifice: sacrifice));
        Assert.False(player.Mana.Pay(Colors(ManaColor.Black), spend: false, reserve: Colors(ManaColor.Green), sacrifice: sacrifice));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(null, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void PlanRituals_ArtifactGrantPreservesBlueReserve_LeavesSourcesUntapped(bool? tablePilot, bool measure)
    {
        var rules = GoldfishCardRules.Default;
        var signet = ManaCard("Arcane Signet", "Artifact",
            "{T}: Add one mana of any color in your commander's color identity.", "{2}", 2, "U", "B");
        var ritual = ManaCard("Dark Ritual", "Instant", "Add {B}{B}{B}.", "{B}", 1, "B");
        var swamp = Land with { Name = "Swamp", LandMana = new Mana(ManaColor.Black, 1) };
        var source = Read(Urza, $"{Construct}\n{Blue}\n{Play}", rules);
        var deck = Deck([Blank], [source, signet, ritual, swamp]) with { CardRules = rules };
        var script = new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true };
        if (tablePilot is bool stack)
        {
            var decks = TableTestDecks.Create();
            decks[0] = deck;
            var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
            var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], script, stackPilot: pilot);
            game.Run(default, active =>
            {
                if (game.Turn == 1)
                {
                    Check(active.Player);
                }
            });
        }
        else
        {
            var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), script).Player!;
            player.Open();
            player.StartOwnTurn();
            Check(player);
        }

        void Check(GoldfishPlayer player)
        {
            Assert.True(player.Hand.Remove(4));
            player.EnterLand(4);
            Assert.True(player.Hand.Remove(1));
            player.Resolve(1);
            (player.Driver as TableGame.Seat)?.Game.StackPilot?.FinishModelAction();
            Assert.Single(player.Board, p => p.Id == -1);
            Assert.True(player.Hand.Remove(2));
            player.Resolve(2);
            var goal = Colors(ManaColor.Black) with { Generic = 3 };
            var reserve = Colors(ManaColor.Blue);
            var plan = player.Mana.PlanRituals(goal, reserve: reserve, manaLeft: measure ? new int[32] : default);
            Assert.Equal([3], plan);
            Assert.All(player.Board, piece => Assert.False(piece.Tapped));
            Assert.Contains(3, player.Hand);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pay_TappedTwoManaArtifact_RemainderCannotPayGrantedColor(bool tapConstruct)
    {
        var rules = GoldfishCardRules.Default;
        var rock = ManaCard("Sol Ring", "Artifact", "{T}: Add {C}{C}.", "{1}", 1, "C");
        var player = Open(rules, Read(Urza, $"{Construct}\n{Blue}\n{Play}", rules), rock);
        var token = player.Board.Single(p => p.Id == -1);
        if (tapConstruct)
        {
            Assert.True(player.Mana.Pay(Colors(ManaColor.Blue)));
            Assert.True(token.Tapped);
        }
        else
        {
            player.Remove(token);
        }
        Assert.True(player.Hand.Remove(2));
        player.Resolve(2);
        Assert.True(player.Mana.Pay(new Cost { Generic = 1 }));
        Assert.True(player.Board.Single(p => p.Id == 2).Tapped);
        Assert.True(player.Mana.Pay(Colors(ManaColor.Colorless), spend: false));
        Assert.False(player.Mana.Pay(Colors(ManaColor.Blue)));
        Assert.True(player.Mana.Pay(Colors(ManaColor.Colorless)));
    }

    private static GoldfishCard ManaCard(string name, string type, string text, string cost, int value, params string[] colors)
    {
        var card = Card(name, type, text, cost, value) with { ProducedMana = colors };
        return Assert.Single(GoldfishCardProfiler.ProfileCards(
            [new DeckCardEntry { Card = card, Quantity = 1 }], GoldfishCardRules.Default).Item2);
    }

    private static GoldfishPlayer.Permanent Deploy(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        var card = player.Card(id);
        var source = new GoldfishPlayer.Permanent(card, id, -1, card.IsLand, false, card.Power);
        player.Board.Add(source);
        return source;
    }

    private static string Rule(string color = "red", string line = Red, bool shared = false) =>
        JsonSerializer.Serialize(new { card = Maker, note = "Grants an artifact tap.", artifactMana = new { color, line, shared } });

    private static GoldfishCard Read(string name, string oracle, GoldfishCardRules rules, string type = "Legendary Creature")
    {
        var data = Card(name, type, oracle, "{2}{U}{U}", 4);
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = data, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private static GoldfishPlayer Open(GoldfishCardRules rules, params GoldfishCard[] cards)
    {
        var deck = Deck([Blank], cards) with { CardRules = rules };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(),
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }).Player!;
        player.Open();
        player.StartOwnTurn();
        Assert.True(player.Hand.Remove(1));
        player.Resolve(1);
        return player;
    }
}
