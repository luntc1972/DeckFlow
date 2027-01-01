using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishLandSacrificeTests
{
    private const string Fair = "Inventors' Fair";
    private const string Vault = "Treasure Vault";
    private const string Upkeep = "At the beginning of your upkeep, if you control three or more artifacts, you gain 1 life.";
    private const string Search = "{4}, {T}, Sacrifice Inventors' Fair: Search your library for an artifact card, reveal it, put it into your hand, then shuffle. Activate only if you control three or more artifacts.";
    private const string Tokens = "{X}{X}, {T}, Sacrifice this land: Create X Treasure tokens.";
    private static GoldfishCard Relic => Blank with { IsPermanent = true, Name = "Relic", Types = CardType.Artifact };

    [Theory]
    [InlineData(Vault, Tokens)]
    [InlineData(Vault, "{X}{X}, {T}, Sacrifice Treasure Vault: Create X Treasure tokens.")]
    [InlineData(Fair, Search)]
    public void Profile_PrintedSacrifice_RequiresOneOwner(string name, string line)
    {
        var card = Read(name, line, GoldfishCardRules.Default);
        Assert.True(card.LandActivation!.Sacrifice);
        Assert.Equal(GoldfishLineStatus.Read, Assert.Single(card.Lines).Status);
        Assert.Empty(card.Effects);
        Assert.Null(Read(name, line + " Draw a card.", GoldfishCardRules.Default).LandActivation);
        var disabled = LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        var off = Read(name, line, disabled);
        Assert.Null(off.LandActivation);
        Assert.Empty(off.Effects);
        Assert.Null(GoldfishPlayer.LandModel(name));
    }

    [Theory]
    [InlineData("{X}", "2", true)]
    [InlineData("{2}", "\"X\"", true)]
    [InlineData("{X}{X}", "\"X\"", false)]
    [InlineData("{X}{R}", "\"X\"", true)]
    public void Load_InconsistentSacrificeOrVariableCost_RejectsRule(string cost, string count, bool sacrifice)
    {
        string json = $$"""
            {"card":"Test site","note":"Invalid cost.","landActivation":{
              "line":"{{cost}}, {T}, Sacrifice this land: Create X Food tokens.","cost":"{{cost}}","tap":true,
              "sacrifice":{{(sacrifice ? "true" : "false")}},"action":"createToken","token":"food","count":{{count}}} }
            """;
        Assert.Contains("landActivation", Assert.Throws<InvalidDataException>(() => LocalRules(json)).Message);
    }

    [Theory]
    [InlineData(0, 3, "landActivation.minimumArtifacts")]
    [InlineData(2, 3, "landActivation.minimumArtifacts")]
    [InlineData(3, 0, "landUpkeep.minimumArtifacts")]
    [InlineData(3, 4, "landUpkeep.minimumArtifacts")]
    public void Load_PrintedArtifactRequirement_RejectsMissingOrDifferentThreshold(int activation, int upkeep, string field)
    {
        static string Minimum(int count) => count == 0 ? "" : $"\"minimumArtifacts\":{count},";
        string json = $$"""
            {
              "card":"{{Fair}}","note":"Search and gain life.",
              "landActivation":{"line":"{{Search}}","cost":"{4}","tap":true,"sacrifice":true,
                {{Minimum(activation)}} "action":"searchToHand","type":"artifact"},
              "landUpkeep":{"line":"{{Upkeep}}",{{Minimum(upkeep)}} "action":"gainLife","count":1}
            }
            """;
        Assert.Contains(field, Assert.Throws<InvalidDataException>(() => LocalRules(json)).Message);
    }

    [Fact]
    public void Activate_SecondName_ReadsDifferentThresholdAndSearchType()
    {
        const string name = "Hidden Valley";
        const string line = "{1}, {T}, Sacrifice this land: Search your library for a creature card, reveal it, put it into your hand, then shuffle. Activate only if you control two or more artifacts.";
        var rules = LocalRules($$"""
            {"card":"{{name}}","note":"Find a creature.","landActivation":{
              "line":"{{line}}","cost":"{1}","tap":true,"sacrifice":true,"action":"searchToHand",
              "type":"creature","minimumArtifacts":2} }
            """);
        var player = Open(rules, Read(name, line, rules), Relic, Relic, Blank, Blank, Blank, Blank,
            Relic with { ManaValue = 7 }, TableTestDecks.Creature("Scout", 1));
        Enter(player, 1);
        Deploy(player, 2);
        player.Mana.Float(new Mana(ManaColor.Blue, 1));
        player.Policy.Activate();
        Assert.DoesNotContain(1, player.Graveyard);
        Deploy(player, 3);
        player.Policy.Activate();
        Assert.Contains(1, player.Graveyard);
        Assert.Contains(9, player.Hand);
        Assert.DoesNotContain(8, player.Hand);
    }

    [Theory]
    [InlineData(true, 40)]
    [InlineData(false, 41)]
    public void StartOwnTurn_PilotUpkeep_InterveningConditionRecheckedAfterPriority(bool removeArtifact, int life)
    {
        var deck = Deck([Blank], [Land with { Name = Fair }, Relic, Relic, Relic]);
        bool responded = false;
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = position =>
            {
                if (!responded && game.Turn == 5 && position == 1 && pilot.CurrentStep == GoldfishStackPilot.TurnStep.Upkeep)
                {
                    var player = game.Seats[0].Player;
                    Assert.Equal(1, pilot.Depth);
                    Assert.Equal(40, player.Driver.Life);
                    player.Remove(player.Board[removeArtifact ? 1 : 0]);
                    responded = true;
                }
            },
        };
        game = Table(deck, pilot);
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                Enter(seat.Player, 1);
                Deploy(seat.Player, 2);
                Deploy(seat.Player, 3);
                Deploy(seat.Player, 4);
            }
            if (game.Turn == 5)
            {
                Assert.True(responded);
                Assert.Equal(life, seat.Player.Driver.Life);
            }
        });
        Assert.True(responded);
    }

    [Theory]
    [InlineData(false, 2, 3, false)]
    [InlineData(false, 3, 2, false)]
    [InlineData(false, 3, 3, true)]
    [InlineData(true, 3, 3, false)]
    public void Upkeep_ThresholdCheckedBothTimes(bool disabled, int before, int after, bool gains)
    {
        var rules = disabled ? LocalRules("""{"card":"Inventors' Fair","enabled":false}""") : GoldfishCardRules.Default;
        var card = Read(Fair, Upkeep + "\n" + Search, rules);
        Assert.Equal(!disabled, card.LandActivation is not null);
        Assert.Equal(disabled ? 0 : 1, card.Effects.Count);
        var player = Open(rules, card, Relic, Relic, Relic);
        Enter(player, 1);
        for (int i = 2; i <= before + 1; i++)
        {
            Deploy(player, i);
        }
        Assert.Equal(before, player.ArtifactCount);
        player.QueueTrigger(Trigger.TurnStart);
        if (before > after)
        {
            player.Remove(player.Board[^1]);
        }
        else if (before < after)
        {
            Deploy(player, 4);
        }
        else
        {
            player.Remove(player.Board[0]);
        }
        player.ResolveTriggers();
        Assert.Equal(gains ? 41d : 40d, player.Driver.Life);
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, true)]
    public void Activate_Search_RequiresFourOtherMana(int mana, bool success)
    {
        var player = Open(GoldfishCardRules.Default, Land with { Name = Fair }, Relic, Relic, Relic, Blank, Blank, Blank, Relic);
        Enter(player, 1);
        Deploy(player, 2);
        Deploy(player, 3);
        player.Mana.Float(new Mana(ManaColor.Blue, mana));
        player.Policy.Activate();
        Assert.DoesNotContain(1, player.Graveyard);
        Deploy(player, 4);
        player.Policy.Activate();
        Assert.Equal(success, player.Graveyard.Contains(1));
        Assert.Equal(success, player.Hand.Contains(8));
        Assert.Equal(success ? 0 : mana + 1, player.Mana.Available);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_Search_ChoosesOnResolutionEvenAfterArtifactLoss(bool removeAll)
    {
        var deck = Deck([Blank], [Land with { Name = Fair }, Relic, Relic, Relic, Blank, Blank, Blank, Relic, Relic]);
        GoldfishPlayer? paying = null;
        bool responded = false;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (paying is null || responded || !paying.Graveyard.Contains(1))
                {
                    return;
                }
                responded = true;
                Assert.Equal(0, paying.Mana.Available);
                Assert.Equal(8, paying.TopCard);
                paying.Remove(paying.Board[0]);
                paying.MillFromTop(removeAll ? 2 : 1);
            },
        };
        var game = Table(deck, pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Enter(player, 1);
            Deploy(player, 2);
            Deploy(player, 3);
            Deploy(player, 4);
            player.Mana.Float(new Mana(ManaColor.Blue, 4));
            paying = player;
            player.Policy.Activate();
            paying = null;
            Assert.True(responded);
            Assert.DoesNotContain(8, player.Hand);
            Assert.Equal(!removeAll, player.Hand.Contains(9));
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void PayLandActivation_VaultPolicy_DoesNotRestrictLegalPayment(int x)
    {
        var player = Open(GoldfishCardRules.Default, Land with { Name = Vault });
        Enter(player, 1);
        var source = Assert.Single(player.Board);
        var ability = source.Card.LandActivation!;
        var choice = new GoldfishPlayer.LandActivationChoice(source, ability, null, null) { X = x };
        if (x > 0)
        {
            player.Mana.Float(new Mana(ManaColor.Blue, 2 * x));
        }
        Assert.False(player.PayLandActivation(choice with { X = x + 1 }, spend: true));
        Assert.True(player.PayLandActivation(choice, spend: false));
        Assert.False(source.Tapped);
        Assert.Contains(source, player.Board);
        Assert.True(player.PayLandActivation(choice, spend: true));
        Assert.Contains(1, player.Graveyard);
        Assert.Equal(0, player.Mana.Available);
        Assert.Equal(0, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        Assert.True(player.ResolveLandActivation(choice));
        Assert.Equal(x, player.ResourceTokenCount(GoldfishTokenType.Treasure));
    }

    [Theory]
    [InlineData(0, false, 4)]
    [InlineData(4, false, 6)]
    [InlineData(0, true, 6)]
    public void PlayOwnTurn_VaultPreservesTreasures_CanTapThemForMana(int otherLands, bool canTap, int expected)
    {
        var player = Open(GoldfishCardRules.Default, Land with { Name = Vault }, Land, Land, Land, Land, Land,
            canTap ? GoldfishJaheiraTests.Jaheira : Blank);
        for (int id = 1; id <= 6; id++)
        {
            Enter(player, id);
        }
        if (canTap)
        {
            Deploy(player, 7);
        }
        player.StartOwnTurn();
        for (int index = otherLands + 1; index < 6; index++)
        {
            player.Tap(player.Board[index]);
        }
        player.MakeTokens(GoldfishTokenType.Treasure, 4);

        player.PlayOwnTurn();

        Assert.Equal(expected, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        Assert.Equal(expected > 4, player.Graveyard.Contains(1));
        if (canTap)
        {
            Assert.Equal(4, player.Board.Count(piece => piece.ResourceToken == GoldfishTokenType.Treasure && piece.Tapped));
        }
    }

    [Theory]
    [InlineData(4, false, true)]
    [InlineData(2, true, true)]
    [InlineData(1, true, false)]
    [InlineData(0, true, false)]
    public void Pay_AutomaticTreasurePayment_ReservesOnlyUnspentTreasures(int lands, bool canTap, bool success)
    {
        var player = Open(GoldfishCardRules.Default, Land, Land, Land, Land,
            canTap ? GoldfishJaheiraTests.Jaheira : Blank);
        for (int id = 1; id <= lands; id++)
        {
            Enter(player, id);
        }
        if (canTap)
        {
            Deploy(player, 5);
        }
        player.StartOwnTurn();
        player.MakeTokens(GoldfishTokenType.Treasure, 4);
        var answer = GoldfishCostParser.Parse("{U}{U}");
        Assert.Equal(success, player.Mana.Pay(new Cost { Generic = 4 }, reserve: answer, preserveTreasures: true));
        Assert.Equal(4, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        Assert.True(player.Mana.Pay(answer));
    }

    [Fact]
    public void Load_UnsupportedArtifactCondition_RejectsUnrestrictedSearch()
    {
        string line = Search.Replace("three or more artifacts", "an artifact");
        string json = $$"""
            {"card":"Local Grounds","note":"Search.",
             "landActivation":{"line":"{{line.Replace(Fair, "Local Grounds")}}","cost":"{4}","tap":true,
               "sacrifice":true,"action":"searchToHand","type":"artifact"} }
            """;
        Assert.Contains("minimumArtifacts", Assert.Throws<InvalidDataException>(() => LocalRules(json)).Message);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void PlayOwnTurn_ReserveBlueAnswerWithTreasures_SameXRegardlessOfBoardOrder(bool treasureFirst, bool dual)
    {
        var counter = Card("Counterspell", "Instant", "Counter target spell.", "{U}{U}", 2);
        var answer = Assert.Single(GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = counter, Quantity = 1 }],
            GoldfishCardRules.Default).Item2);
        var colors = dual ? ManaColor.Green | ManaColor.White : ManaColor.Green;
        var forest = Land with { LandMana = new Mana(colors, 1) };
        var deck = Deck([Blank], [Land with { Name = Vault }, forest, forest, forest, forest, forest,
            GoldfishJaheiraTests.Jaheira, answer]);
        var game = Table(deck, new GoldfishStackPilot { UseCardModels = true });
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            seat.OwnTurns = 4;
            player.Draw(1);
            Deploy(player, 7);
            if (treasureFirst)
            {
                player.MakeTokens(GoldfishTokenType.Treasure, 4);
            }
            for (int i = 1; i <= 6; i++)
            {
                Enter(player, i);
            }
            if (!treasureFirst)
            {
                player.MakeTokens(GoldfishTokenType.Treasure, 4);
            }
            Assert.Contains(8, player.Hand);
            Assert.NotNull(player.Policy.TableReserve());
            player.PlayOwnTurn();
            Assert.Contains(1, player.Graveyard);
            Assert.Equal(7, player.ResourceTokenCount(GoldfishTokenType.Treasure));
            Assert.True(player.Mana.Pay(answer.CastingCost, spend: false));
        });
    }

    [Fact]
    public void PayLandActivation_ExplicitVaultPayment_CanSpendTreasures()
    {
        var player = Open(GoldfishCardRules.Default, Land with { Name = Vault });
        Enter(player, 1);
        var source = Assert.Single(player.Board);
        var choice = new GoldfishPlayer.LandActivationChoice(source, source.Card.LandActivation!, null, null) { X = 2 };
        player.MakeTokens(GoldfishTokenType.Treasure, 4);
        Assert.True(player.PayLandActivation(choice, spend: true));
        Assert.Equal(0, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        Assert.True(player.ResolveLandActivation(choice));
        Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Treasure));
    }

    [Theory]
    [InlineData(5, 0)]
    [InlineData(6, 2)]
    [InlineData(7, 3)]
    public void PlayOwnTurn_Vault_BoundsXByOtherSourcesAfterCombat(int lands, int expected)
    {
        var vault = Land with { Name = Vault, Types = CardType.Artifact | CardType.Land, LandMana = new Mana(ManaColor.Colorless, 3) };
        var player = Open(GoldfishCardRules.Default, vault, Land, Land, Land, Land, Land, Land);
        for (int id = 1; id <= lands; id++)
        {
            Enter(player, id);
        }
        player.Hand.Clear();
        player.StartOwnTurn();
        player.Policy.Activate();
        Assert.DoesNotContain(1, player.Graveyard);
        player.PlayOwnTurn();
        Assert.Equal(expected, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        Assert.Equal(expected > 0, player.Graveyard.Contains(1));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(1, 2)]
    public void PlayOwnTurn_PilotVault_PostcombatOnlyAndRequiresTwoPayableX(int tapped, int expected)
    {
        var deck = Deck([Blank], [Land with { Name = Vault }, Land, Land, Land, Land, Land]);
        GoldfishPlayer? paying = null;
        bool responded = false;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (paying is null || responded || !paying.Graveyard.Contains(1))
                {
                    return;
                }
                Assert.True(paying.AfterCombat);
                Assert.Equal(0, paying.ResourceTokenCount(GoldfishTokenType.Treasure));
                Assert.Equal(0, paying.Mana.Available);
                responded = true;
            },
        };
        var game = Table(deck, pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            for (int id = 1; id <= 6; id++)
            {
                Enter(player, id);
                if (id > 6 - tapped)
                {
                    player.Tap(player.Board[^1]);
                }
            }
            paying = player;
            player.PlayOwnTurn();
            paying = null;
            Assert.Equal(expected > 0, responded);
            Assert.Equal(expected > 0, player.Graveyard.Contains(1));
            Assert.Equal(expected, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        });
    }

    [Fact]
    public void Activate_VariableTokenRule_UsesDataUnderAnotherNameAndLocksXBeforePriority()
    {
        const string name = "Hidden Cache";
        const string line = "{X}, {T}, Sacrifice this land: Create X Food tokens.";
        var rules = LocalRules($$"""
            {"card":"{{name}}","note":"Cash out.","landActivation":{
              "line":"{{line}}","cost":"{X}","tap":true,"sacrifice":true,"action":"createToken","token":"food","count":"X"} }
            """);
        var deck = Deck([Blank], [Read(name, line, rules)]) with { CardRules = rules };
        GoldfishPlayer? paying = null;
        bool responded = false;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (paying is null || responded || !paying.Graveyard.Contains(1))
                {
                    return;
                }
                responded = true;
                Assert.Equal(0, paying.Mana.Available);
                Assert.Equal(0, paying.ResourceTokenCount(GoldfishTokenType.Food));
                paying.Mana.Float(new Mana(ManaColor.Blue, 5));
            },
        };
        var game = Table(deck, pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Enter(player, 1);
            player.Mana.Float(new Mana(ManaColor.Blue, 3));
            paying = player;
            player.Policy.Activate();
            paying = null;
            Assert.True(responded);
            Assert.Equal(3, player.ResourceTokenCount(GoldfishTokenType.Food));
        });
    }

    private static TableGame Table(GoldfishDeck deck, GoldfishStackPilot pilot) =>
        new([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);

    private static void Enter(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        player.EnterLand(id);
    }

    private static GoldfishCard Read(string name, string text, GoldfishCardRules rules)
    {
        var source = Card(name, name == Vault ? "Artifact Land" : "Legendary Land", text) with { ProducedMana = ["C"] };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private static GoldfishPlayer Open(GoldfishCardRules rules, params GoldfishCard[] cards)
    {
        var deck = Deck([Blank], cards) with { CardRules = rules };
        var script = new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        return player;
    }

    private static void Deploy(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        player.Resolve(id);
    }
}
