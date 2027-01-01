using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishLandChannelTests
{
    private const string Boseiju = "Boseiju, Who Endures";
    private const string Otawara = "Otawara, Soaring City";
    private const string Discount = " This ability costs {1} less to activate for each legendary creature you control.";
    private const string Destroy = "Channel — {1}{G}, Discard this card: Destroy target artifact, enchantment, or nonbasic land an opponent controls. That player may search their library for a land card with a basic land type, put it onto the battlefield, then shuffle." + Discount;
    private const string Bounce = "Channel — {3}{U}, Discard this card: Return target artifact, creature, enchantment, or planeswalker to its owner's hand." + Discount;
    private const string Local = "Tide Gate";
    private const string LocalRule = $$"""
        { "card":"Tide Gate", "note":"Local example", "landChannel":{
          "line":"{{Bounce}}", "cost":"{3}{U}", "discount":"legendaryCreatures", "action":"returnToHand",
          "targets":["artifact","creature","enchantment","planeswalker"] } }
        """;

    private static GoldfishCard Relic => Spell("Relic", 5) with { IsPermanent = true, Types = CardType.Artifact };
    private static GoldfishCard Legend => Creature("Legend", 2) with { IsLegendary = true };
    private static GoldfishCard Typed => Land with
    {
        Name = "Typed Dual",
        LandTypes = ManaColor.Red | ManaColor.Blue,
        IsBasicLand = false,
        EntersUntapped = false,
    };

    [Theory]
    [InlineData(false, Boseiju)]
    [InlineData(true, Boseiju)]
    [InlineData(false, Otawara)]
    [InlineData(true, Otawara)]
    public void Activate_LegendaryCreatureDiscount_PaysDiscardsAndResolvesOnce(bool stack, string name)
    {
        bool destroy = name == Boseiju;
        var listener = Legend with { Effects = [new Effect(EffectKind.LifeGain, Trigger.OwnCardDiscarded, 1)] };
        bool priority = false;
        Play(stack, Printed(name), Relic, (active, rival) =>
        {
            var player = active.Player;
            Deploy(player, 2);
            player.Mana.Float(new Mana(destroy ? ManaColor.Green : ManaColor.Blue, destroy ? 1 : 3));
            var life = active.Life;
            player.ActivateLandModels();
            Assert.Equal(stack, priority);
            Assert.Equal(life + 1, active.Life);
            Assert.Equal(0, player.Mana.Available);
            Assert.DoesNotContain(1, player.Hand);
            Assert.Equal(1, player.Graveyard.Count(id => id == 1));
            Assert.DoesNotContain(rival.Player.Board, piece => piece.Id == 1);
            Assert.Equal(!destroy, rival.Player.Hand.Contains(1));
            Assert.Equal(destroy, rival.Player.Board.Any(piece => piece.Id == 8 && piece.Tapped));
            Assert.Contains(9, rival.Player.Library.ToArray());
        }, listener, (active, rival) =>
        {
            if (priority)
            {
                return;
            }
            priority = true;
            Assert.Equal(0, active.Player.Mana.Available);
            Assert.DoesNotContain(1, active.Player.Hand);
            Assert.Contains(1, active.Player.Graveyard);
            Assert.Contains(rival.Player.Board, piece => piece.Id == 1);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Resolve_LegalNonbasicLand_OffersSearchEvenWhenIndestructible(bool stack, bool indestructible)
    {
        var target = Land with { Name = "Utility", IsBasicLand = false, LandTypes = ManaColor.None };
        Play(stack, Printed(Boseiju), target, (active, rival) =>
        {
            active.Player.Mana.Float(new Mana(ManaColor.Green, 2));
            active.Player.ActivateLandModels();
            Assert.Equal(indestructible, rival.Player.Board.Any(piece => piece.Id == 1));
            Assert.Contains(rival.Player.Board, piece => piece.Id == 8);
            Assert.DoesNotContain(8, rival.Player.Library.ToArray());
            Assert.Contains(9, rival.Player.Library.ToArray());
        }, beforePriority: (_, rival) =>
        {
            if (indestructible)
            {
                rival.Player.Board[0].TemporaryIndestructible = true;
            }
        });
    }

    [Theory]
    [InlineData("protection")]
    [InlineData("replay")]
    [InlineData("removed")]
    public void Resolve_TargetNoLongerLegal_KeepsCostsAndSkipsSearch(string change)
    {
        bool changed = false;
        Play(true, Printed(Boseiju), Relic, (active, rival) =>
        {
            active.Player.Mana.Float(new Mana(ManaColor.Green, 2));
            active.Player.ActivateLandModels();
            Assert.True(changed);
            Assert.Equal(0, active.Player.Mana.Available);
            Assert.Single(active.Player.Graveyard, id => id == 1);
            Assert.Equal(change != "removed", rival.Player.Board.Any(piece => piece.Id == 1));
            Assert.Contains(8, rival.Player.Library.ToArray());
        }, beforePriority: (_, rival) =>
        {
            if (changed)
            {
                return;
            }
            changed = true;
            var target = rival.Player.Board[0];
            if (change == "protection")
            {
                TableProtection.Grant(rival.Player);
            }
            else
            {
                rival.Player.ReturnToHand(target);
                if (change == "replay")
                {
                    Deploy(rival.Player, 1);
                }
            }
        });
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("incomplete")]
    [InlineData("mana")]
    [InlineData("basic")]
    [InlineData("hexproof")]
    [InlineData("shroud")]
    [InlineData("protection")]
    [InlineData("wrongType")]
    public void Activate_InvalidCostRuleOrTarget_DoesNotSpend(string reason)
    {
        var rules = reason == "disabled" ? LocalRules($$"""{"card":"{{Boseiju}}","enabled":false}""") : GoldfishCardRules.Default;
        var card = Printed(Boseiju, rules, reason == "incomplete" ? Destroy.Replace(Discount, "") : null);
        var target = reason switch
        {
            "basic" => Land,
            "wrongType" => Creature("Rival", 4),
            "hexproof" => Relic with { OracleText = "Hexproof" },
            "shroud" => Relic with { OracleText = "Shroud" },
            "protection" => Relic with { OracleText = "Protection from colorless" },
            _ => Relic,
        };
        Play(false, card, target, (active, rival) =>
        {
            active.Player.Mana.Float(new Mana(reason == "mana" ? ManaColor.Blue : ManaColor.Green, 2));
            active.Player.ActivateLandModels();
            Assert.Contains(1, active.Player.Hand);
            Assert.Equal(2, active.Player.Mana.Available);
            Assert.Contains(rival.Player.Board, p => p.Id == 1);
        }, rules: rules);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Activate_LocalDifferentName_OnlyLegendaryCreaturesDiscountGenericMana(bool stack)
    {
        var rules = LocalRules(LocalRule);
        Play(stack, Printed(Local, rules), Creature("Rival", 3), (active, rival) =>
        {
            Deploy(active.Player, 2);
            active.Player.Mana.Float(new Mana(ManaColor.Blue, 3));
            active.Player.ActivateLandModels();
            Assert.Equal(3, active.Player.Mana.Available);
            Assert.Contains(1, active.Player.Hand);
            active.Player.Mana.Float(new Mana(ManaColor.Colorless, 1));
            active.Player.ActivateLandModels();
            Assert.Equal(0, active.Player.Mana.Available);
            Assert.Contains(1, rival.Player.Hand);
        }, Relic with { IsLegendary = true }, rules: rules);
    }

    [Theory]
    [InlineData("Counter target spell.")]
    [InlineData("Copy target instant or sorcery spell. You may choose new targets for the copy.")]
    public void Respond_SparseChannel_IsNotASpellAndCannotBeAnsweredAsOne(string answer)
    {
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 2, 1)) { UseCardModels = true, RecordTrace = true };
        var channel = Land with { Name = Otawara, IsBasicLand = false, LandTypes = ManaColor.None };
        var deck = Deck([Blank], [channel]);
        var rival = Deck([Blank], [Relic, TableAnswerTestDecks.Interaction(answer), TableAnswerTestDecks.Island]);
        var game = new TableGame([deck, rival, Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var opponent = game.Seats[1];
            Deploy(opponent.Player, 1);
            Deploy(opponent.Player, 3);
            active.Player.Mana.Float(new Mana(ManaColor.Blue, 4));
            active.Player.ActivateLandModels();
            Assert.Equal(0, pilot.UnusedAnswers);
            Assert.Contains(pilot.Trace, row => row.Contains("no target spell", StringComparison.Ordinal));
            Assert.Equal(0, opponent.CounterspellsUsed);
            Assert.Contains(2, opponent.Player.Hand);
            Assert.Contains(1, opponent.Player.Hand);
            Assert.False(Assert.Single(opponent.Player.Board).Tapped);
            Assert.Single(active.Player.Graveyard, id => id == 1);
            Assert.Equal(StackOutcome.Resolved, pilot.RootOutcome);
        });
    }

    [Theory]
    [InlineData(Boseiju, "", false)]
    [InlineData(Otawara, "", true)]
    [InlineData(Otawara, "Hexproof", true)]
    [InlineData(Otawara, "Hexproof from colorless", true)]
    [InlineData(Otawara, "Shroud", false)]
    [InlineData(Otawara, "Protection from colorless", false)]
    public void Activate_ExplicitOwnTarget_BounceRespectsShroudButNotHexproof(string name, string text, bool legal)
    {
        Play(true, Printed(name), Land, (active, _) =>
        {
            var player = active.Player;
            Deploy(player, 2);
            var own = Assert.Single(player.Board);
            TableProtection.Grant(player);
            int mana = name == Otawara ? 4 : 2;
            player.Mana.Float(new Mana(name == Otawara ? ManaColor.Blue : ManaColor.Green, mana));
            player.ActivateLandModels();
            Assert.Contains(1, player.Hand);
            Assert.Equal(mana, player.Mana.Available);
            var ability = player.Card(1).LandChannel!;
            var choice = new GoldfishPlayer.ChannelChoice(1, ability, active, own);
            Assert.Equal(legal, active.Game.StackPilot!.ActivateChannel(active, choice));
            Assert.Equal(legal, player.Hand.Contains(2));
            Assert.Equal(!legal, player.Hand.Contains(1));
            Assert.Equal(legal ? 0 : mana, player.Mana.Available);
        }, Relic with { OracleText = text });
    }

    [Theory]
    [InlineData("Hexproof", false)]
    [InlineData("Flying, hexproof from blue", true)]
    [InlineData("Hexproof from each color", true)]
    [InlineData("Hexproof from colorless", false)]
    [InlineData("Hexproof from blue and from colorless", false)]
    public void Activate_OpposingHexproof_UsesPrintedSourceColorInsteadOfCost(string text, bool legal)
    {
        Play(true, Printed(Otawara), Relic with { OracleText = text }, (active, rival) =>
        {
            active.Player.Mana.Float(new Mana(ManaColor.Blue, 4));
            active.Player.ActivateLandModels();
            Assert.Equal(legal, rival.Player.Hand.Contains(1));
            Assert.Equal(!legal, active.Player.Hand.Contains(1));
            Assert.Equal(legal ? 0 : 4, active.Player.Mana.Available);
        });
    }

    [Fact]
    public void Activate_ColoredSource_HexproofFromEachColorBlocksReturn()
    {
        var colored = Printed(Otawara) with { PermanentColors = ManaColor.Blue };
        Play(true, colored, Relic with { OracleText = "Hexproof from each color" }, (active, rival) =>
        {
            active.Player.Mana.Float(new Mana(ManaColor.Blue, 4));
            active.Player.ActivateLandModels();
            Assert.Contains(1, active.Player.Hand);
            Assert.Contains(rival.Player.Board, p => p.Id == 1);
        });
    }

    [Theory]
    [InlineData("Creatures you control have flying, indestructible, and haste.", true)]
    [InlineData("Flying, indestructible (Damage and effects that say destroy do not destroy it.)", false)]
    public void Activate_Destruction_DistinguishesGrantsFromIntrinsicKeywords(string text, bool spend)
    {
        Play(true, Printed(Boseiju), Relic with { OracleText = text }, (active, rival) =>
        {
            active.Player.Mana.Float(new Mana(ManaColor.Green, 2));
            active.Player.ActivateLandModels();
            Assert.Equal(spend, active.Player.Graveyard.Contains(1));
            Assert.Equal(!spend, rival.Player.Board.Exists(p => p.Id == 1));
        });
    }

    [Fact]
    public void Activate_ExpiredLegendDiscount_RechecksPriceBeforeCommitment()
    {
        Play(true, Printed(Boseiju), Relic, (active, rival) =>
        {
            var player = active.Player;
            Deploy(player, 2);
            player.Mana.Float(new Mana(ManaColor.Green, 1));
            var ability = player.Card(1).LandChannel!;
            var choice = new GoldfishPlayer.ChannelChoice(1, ability, rival, rival.Player.Board[0]);
            Assert.True(player.CanPayChannel(choice, out _));
            player.Remove(player.Board[0]);
            Assert.False(active.Game.StackPilot!.ActivateChannel(active, choice));
            Assert.Contains(1, player.Hand);
            Assert.Equal(1, player.Mana.Available);
            Assert.Single(rival.Player.Board);
        }, Legend);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void Activate_KnownIndestructible_SkipsOrChoosesDestructiblePermanent(bool stack, bool alternative)
    {
        Play(stack, Printed(Boseiju), Relic with { OracleText = "Indestructible" }, (active, rival) =>
        {
            if (alternative)
            {
                Deploy(rival.Player, 2);
            }
            var other = rival.Player.Board.Find(p => p.Id == 2);
            Assert.Equal(alternative, other is not null);
            var player = active.Player;
            player.Mana.Float(new Mana(ManaColor.Green, 2));
            player.ActivateLandModels();

            Assert.Contains(rival.Player.Board, p => p.Id == 1);
            Assert.Equal(alternative, other?.Removed == true);
            Assert.DoesNotContain(rival.Player.Board, p => p.Id == 2);
            Assert.Equal(!alternative, player.Hand.Contains(1));
            Assert.Equal(alternative, rival.Player.Board.Exists(p => p.Id == 8));
            Assert.Equal(alternative ? 0 : 2, player.Mana.Available);
        }, otherTarget: Relic with { Name = "Small Relic", ManaValue = 2 });
    }

    [Fact]
    public void Activate_OutsideMainDecision_LeavesChannelAndManaAvailable()
    {
        Play(true, Printed(Boseiju), Relic, (active, rival) =>
        {
            active.Player.Mana.Float(new Mana(ManaColor.Green, 2));
            active.MainPhase = false;
            active.Player.ActivateLandModels();
            Assert.Contains(1, active.Player.Hand);
            Assert.Equal(2, active.Player.Mana.Available);
            Assert.Single(rival.Player.Board);
            active.MainPhase = true;
            active.Player.ActivateLandModels();
            Assert.DoesNotContain(1, active.Player.Hand);
        });
    }

    [Fact]
    public void Activate_SkipsInvalidFirstChannel_DiscardsOnlyPaidSource()
    {
        Play(true, Printed(Boseiju), Creature("Rival", 2), (active, rival) =>
        {
            active.Player.Mana.Float(new Mana(ManaColor.Blue, 4));
            active.Player.ActivateLandModels();
            Assert.Contains(1, active.Player.Hand);
            Assert.DoesNotContain(2, active.Player.Hand);
            Assert.Single(active.Player.Graveyard, id => id == 2);
            Assert.Contains(1, rival.Player.Hand);
        }, Printed(Otawara));
    }

    [Fact]
    public void Load_InvalidChannelDefinition_RejectsMismatches()
    {
        Assert.Throws<InvalidDataException>(() => LocalRules(LocalRule.Replace("\"{3}{U}\"", "\"{2}{U}\"")));
        Assert.Throws<InvalidDataException>(() => LocalRules(LocalRule.Replace("\"artifact\",", "")));
        Assert.Throws<InvalidDataException>(() => LocalRules(LocalRule.Replace("returnToHand", "destroy")));
        Assert.Throws<InvalidDataException>(() => LocalRules(LocalRule.Replace("legendaryCreatures", "legends")));
        var rules = LocalRules(LocalRule);
        Assert.Throws<InvalidDataException>(() => Printed(Local, rules, Bounce.Replace(Discount, "")));
        Assert.Throws<InvalidDataException>(() => Printed(Local, rules, type: "Artifact"));
    }

    private static GoldfishCard Printed(string name, GoldfishCardRules? rules = null, string? text = null, string type = "Legendary Land")
    {
        string oracle = name == Boseiju ? "{T}: Add {G}.\n" + (text ?? Destroy) : "{T}: Add {U}.\n" + (text ?? Bounce);
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = Card(name, type, oracle), Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules ?? GoldfishCardRules.Default);
        return Assert.Single(deck.Library, card => card.Name == name);
    }

    private static void Play(bool stack, GoldfishCard channel, GoldfishCard target, Action<TableGame.Seat, TableGame.Seat> act,
        GoldfishCard? helper = null, Action<TableGame.Seat, TableGame.Seat>? beforePriority = null, GoldfishCardRules? rules = null,
        GoldfishCard? otherTarget = null)
    {
        var deck = Deck([Blank], [channel, helper ?? Blank]) with { CardRules = rules ?? GoldfishCardRules.Default };
        var rival = Deck([Blank], [target, otherTarget ?? Blank, .. Enumerable.Repeat(Blank, 5), Typed,
            Land with { Name = "Untyped", LandTypes = ManaColor.None, IsBasicLand = false }]);
        Action? respond = null;
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true, BeforePriority = _ => respond?.Invoke() } : null;
        var game = new TableGame([deck, rival, Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            ran = true;
            var opponent = game.Seats[1];
            Deploy(opponent.Player, 1);
            respond = () => beforePriority?.Invoke(seat, opponent);
            act(seat, opponent);
            respond = null;
        });
        Assert.True(ran);
    }

    private static void Deploy(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        if (player.Card(id).IsLand)
        {
            player.EnterLand(id);
        }
        else
        {
            player.Resolve(id);
        }
    }
}
