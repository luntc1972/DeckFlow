using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises Jaheira's resource-token mana and reserve accounting.</summary>
public sealed class GoldfishJaheiraTests
{
    internal static readonly GoldfishCard Jaheira = Assert.Single(GoldfishCardProfilerTests.Profile(
        GoldfishCardProfilerTests.Card("Jaheira, Friend of the Forest", "Legendary Creature — Human Elf Druid",
            "Tokens you control have \"{T}: Add {G}.\""
            + "\nChoose a Background (You can have a Background as a second commander.)", "{2}{G}", 3)
        with
        {
            Power = "2",
            Toughness = "3",
        }).Library, card => card.Name == "Jaheira, Friend of the Forest");

    /// <summary>Only untapped eligible tokens can fund green. Paying taps the exact token and leaves it in play.</summary>
    [Fact]
    public void Pay_JaheiraTapsUntappedClueNotTappedFoodOrNewCreature()
    {
        GoldfishPlayer player = CreatePlayer();
        player.MakeTokens(GoldfishTokenType.Clue, 1);
        player.MakeTokens(GoldfishTokenType.Food, 1, tapped: true);
        GoldfishPlayer.Permanent creature = GoldfishEffects.CreateToken(player, 1);

        Assert.False(player.Mana.Pay(Color(ManaColor.Green, 2), spend: false));
        Assert.True(player.Mana.Pay(Color(ManaColor.Green)));
        GoldfishPlayer.Permanent clue = Assert.Single(player.Board, source => source.ResourceToken == GoldfishTokenType.Clue);
        Assert.True(clue.Tapped);
        Assert.False(creature.Tapped);
        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Clue));
        Assert.False(player.Mana.Pay(Color(ManaColor.Green)));
    }

    /// <summary>A Treasure cannot fund two costs and is kept only when its granted green ability pays.</summary>
    [Theory]
    [InlineData(ManaColor.Green, 1)]
    [InlineData(ManaColor.Blue, 0)]
    public void Pay_JaheiraTreasureUsesOnlyOneManaAbility(ManaColor color, int remaining)
    {
        GoldfishPlayer player = CreatePlayer();
        player.MakeTokens(GoldfishTokenType.Treasure, 1);

        Assert.False(player.Mana.Pay(Color(ManaColor.Green, 2), spend: false));
        Assert.True(player.Mana.Pay(Color(color)));
        Assert.Equal(remaining, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        Assert.False(player.Mana.Pay(Color(ManaColor.Green)));
        if (remaining > 0)
        {
            Assert.True(Assert.Single(player.Board, source => source.ResourceToken == GoldfishTokenType.Treasure).Tapped);
        }
    }

    /// <summary>Preserves mana for a held answer even when many individual token sources are available.</summary>
    [Fact]
    public void Pay_ManyPhysicalTokenSources_PreservesTheAnswerReserve()
    {
        const int sources = 90_000;
        GoldfishPlayer player = CreatePlayer();
        player.MakeTokens(GoldfishTokenType.Clue, sources);
        Cost green = Color(ManaColor.Green);

        Assert.True(player.Mana.Pay(green, reserve: green));
        Assert.Equal(sources, player.ResourceTokenCount(GoldfishTokenType.Clue));
        Assert.Single(player.Board, piece => piece.Tapped && piece.ResourceToken == GoldfishTokenType.Clue);
        Assert.True(player.Mana.Pay(green, spend: false));
    }

    [Theory]
    [InlineData("blue", "U", ManaColor.Blue)]
    [InlineData("red", "R", ManaColor.Red)]
    [InlineData("colorless", "C", ManaColor.Colorless)]
    public void Pay_LocalGrant_OnlyLiveSourcesAndReadyTokensPay(string color, string symbol, ManaColor produced)
    {
        var grant = ReadGrant(symbol, color);
        var player = CreatePlayer(grant);
        var source = Assert.Single(player.Board);
        source.Tapped = true;
        player.MakeTokens(GoldfishTokenType.Food, 1, tapped: true);
        player.MakeTokens(GoldfishTokenType.Clue, 1);
        var newCreature = GoldfishEffects.CreateToken(player, 1);
        Assert.False(player.Mana.Pay(Color(ManaColor.Green), spend: false));
        Assert.False(player.Mana.Pay(Color(produced, 2), spend: false));
        Assert.True(player.Mana.Pay(Color(produced), spend: false));
        player.RemoveFromBoard(source);
        Assert.False(player.Mana.Pay(Color(produced), spend: false));
        Assert.False(newCreature.Tapped);
    }

    [Fact]
    public void Pay_TokenGrant_RequiresActiveTierAndSurvivingSourceForReserve()
    {
        var grant = Jaheira with { Effects = [Assert.Single(Jaheira.Effects) with { MinimumCharge = 2 }] };
        var player = CreatePlayer(grant);
        var source = Assert.Single(player.Board);
        player.MakeTokens(GoldfishTokenType.Clue, 2);
        var green = Color(ManaColor.Green);
        Assert.False(player.Mana.Pay(green, spend: false));
        source.Charge = 2;
        Assert.True(player.Mana.Pay(green, spend: false, reserve: green));
        Assert.False(player.Mana.Pay(green, reserve: green, sacrifice: source));
        Assert.DoesNotContain(player.Board, p => p.Tapped);
        Assert.True(player.Mana.Pay(green, spend: false, sacrifice: source));
    }

    [Fact]
    public void Pay_LegacyTokenGreenMana_StillPaysOnlyGreen()
    {
        var player = CreatePlayer(ReadGrant("G", null));
        player.MakeTokens(GoldfishTokenType.Clue, 1);
        Assert.False(player.Mana.Pay(Color(ManaColor.Blue)));
        Assert.True(player.Mana.Pay(Color(ManaColor.Green)));
    }

    [Theory]
    [InlineData("G", "red")]
    [InlineData("G", "unknown")]
    [InlineData("U", null)]
    public void Read_GrantDisagreesWithPrintedColor_RejectsDocument(string symbol, string? color) =>
        Assert.Throws<InvalidDataException>(() => ReadGrant(symbol, color));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pay_GrantedColorsAtTable_TreasureAndClueAreOneSourceEach(bool stack)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([ReadGrant("U", "blue"), Jaheira], [Blank]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool observed = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = active.Player;
            player.Resolve(0, entersTapped: true);
            player.Resolve(1, entersTapped: true);
            player.MakeTokens(GoldfishTokenType.Treasure, 1);
            Cost both = GoldfishCostParser.Parse("{U}{G}");
            Assert.False(player.Mana.Pay(both));
            Assert.False(player.Mana.Pay(Color(ManaColor.Blue), reserve: Color(ManaColor.Green)));
            var treasure = Assert.Single(player.Board, p => p.ResourceToken == GoldfishTokenType.Treasure);
            Assert.False(treasure.Tapped);
            player.MakeTokens(GoldfishTokenType.Clue, 1);
            Assert.True(player.Mana.Pay(both, spend: false));
            Assert.True(player.Mana.Pay(Color(ManaColor.Blue, 2), spend: false));
            Assert.True(player.Mana.Pay(Color(ManaColor.Green, 2), spend: false));
            Assert.False(player.Mana.Pay(Color(ManaColor.Blue, 3), spend: false));
            Assert.True(player.Mana.Pay(both));
            Assert.True(treasure.Tapped);
            Assert.True(Assert.Single(player.Board, p => p.ResourceToken == GoldfishTokenType.Clue).Tapped);
            Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Treasure));
            Assert.False(player.Mana.Pay(Color(ManaColor.Blue)));
            Assert.Null(pilot?.StopReason);
            observed = true;
        });
        Assert.True(observed);
    }

    [Fact]
    public void Pay_LegendaryTokenAfterCombat_OffersColorlessWhileGrantSourceSurvives()
    {
        var grant = ReadGrant("C", "colorless");
        var legendaryMana = TableTestDecks.Creature("Legendary mana sponsor", 1,
            new Effect(EffectKind.LegendaryCreatureMana, Trigger.Continuous, 1));
        var game = new GoldfishGame(Deck([grant, legendaryMana], [Blank]), null, 1, 0, new GoldfishStatistics(),
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true });
        var player = game.Player!;
        player.Open();
        player.Resolve(0, entersTapped: true);
        player.Resolve(1, entersTapped: true);
        var sponsor = Assert.Single(player.Board, p => p.Id == 0);
        var legend = TableTestDecks.Creature("Legendary token", 1) with { IsLegendary = true, HasVigilance = true };
        var token = new GoldfishPlayer.Permanent(legend, -1, -1, false, false, 1, ownerTurns: -1);
        player.Board.Add(token);
        player.PlayOwnTurn();

        Assert.True(player.Mana.CanTapLegendaryCreature);
        var colorless = Color(ManaColor.Colorless);
        Assert.True(player.Mana.Pay(Color(ManaColor.Green), spend: false));
        Assert.True(player.Mana.Pay(colorless, spend: false));
        Assert.False(player.Mana.Pay(GoldfishCostParser.Parse("{G}{C}")));
        Assert.False(token.Tapped);

        player.Mana.Float(new Mana(ManaColor.Red, 1));
        var red = Color(ManaColor.Red);
        Assert.True(player.Mana.Pay(red, spend: false, reserve: colorless));
        Assert.False(player.Mana.Pay(red, reserve: colorless, sacrifice: sponsor));
        Assert.True(player.Mana.Pay(red, spend: false, reserve: Color(ManaColor.Green), sacrifice: sponsor));
        Assert.True(player.Mana.Pay(colorless));
        Assert.True(token.Tapped);
        Assert.False(player.Mana.Pay(Color(ManaColor.Green)));
    }

    [Fact]
    public void Pay_TokenWithNativeTap_ChoosesEitherColorButStillTapsOnce()
    {
        var player = CreatePlayer();
        var manaCreature = TableTestDecks.Creature("Token druid", 1) with { PermanentMana = new Mana(ManaColor.Red, 1) };
        var token = new GoldfishPlayer.Permanent(manaCreature, -1, -1, false, false, 1, ownerTurns: -1);
        player.Board.Add(token);
        Assert.False(player.Mana.Pay(GoldfishCostParser.Parse("{G}{R}")));
        Assert.True(player.Mana.Pay(Color(ManaColor.Red), spend: false));
        Assert.True(player.Mana.Pay(Color(ManaColor.Green)));
        Assert.True(token.Tapped);
        Assert.False(player.Mana.Pay(Color(ManaColor.Red)));
    }

    internal static GoldfishCard ReadGrant(string symbol, string? color)
    {
        const string name = "Token sponsor";
        string text = "Tokens you control have \"{T}: Add {" + symbol + "}.\"";
        string kind = color is null ? "tokenGreenMana" : "grantTokenMana";
        string field = color is null ? "" : ",\"color\":\"" + color + "\"";
        var rules = GoldfishMerchantTests.LocalRules($$"""
            {"card":"Token sponsor","note":"A token tap grant.","abilities":[
              {"line":{{System.Text.Json.JsonSerializer.Serialize(text)}},"requires":"creature","when":"continuous","kind":"{{kind}}"{{field}}}
            ]}
            """);
        var source = GoldfishCardProfilerTests.Card(name, "Creature", text, "{2}", 2) with { Power = "1", Toughness = "1" };
        var (_, cards) = GoldfishCardProfiler.ProfileCards(
            [new DeckFlow.Core.Manabase.DeckCardEntry { Card = source, Quantity = 1 }], rules);
        return Assert.Single(cards);
    }

    /// <summary>Builds a test cost for the requested colored symbols.</summary>
    private static Cost Color(ManaColor color, int quantity = 1) =>
        new() { Symbols = Enumerable.Repeat(new Symbol(color), quantity).ToArray() };

    /// <summary>Creates a player with the specified token-mana fixtures.</summary>
    private static GoldfishPlayer CreatePlayer(GoldfishCard? source = null)
    {
        source ??= Jaheira;
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        GoldfishPlayer player = new GoldfishGame(Deck([source], [Blank]), null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        player.Board.Add(new GoldfishPlayer.Permanent(source, 0, 0, false, false, source.Power, 0));
        return player;
    }
}
