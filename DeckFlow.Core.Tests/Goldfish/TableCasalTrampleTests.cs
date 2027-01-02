using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;
using ScryfallFaceData = DeckFlow.Core.Manabase.ScryfallFaceData;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies Casal's combat transformation and the table's modeled trample assignments.</summary>
public sealed class TableCasalTrampleTests
{
    /// <summary>Checks the paid attack transformation preserves the permanent and reverses at upkeep.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Attack_CasalPaysForSamePermanentTransformationAndRestoresAtUpkeep(bool green)
    {
        GoldfishCard casal = Casal();
        GoldfishCard legendary = Body("Other legendary", 2, 2) with { IsLegendary = true };
        GoldfishCard ordinary = Body("Other creature", 2, 2);
        GoldfishCard source = green ? Land with { Name = "Forest", LandMana = new Mana(ManaColor.Green, 1), LandTypes = ManaColor.Green } : Island;
        var decks = TableTestDecks.Create();
        decks[2] = Deck([casal], [legendary, ordinary, source, Island]);
        TableGame game = Game(decks);
        Permanent? traveler = null;
        Permanent? ally = null;
        bool checkedReversion = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                var placed = Place(active, 0);
                var otherLegendary = Place(active, 1);
                var otherCreature = Place(active, 2);
                traveler = placed;
                ally = otherLegendary;
                GoldfishEffects.AddPowerCounters(active.Player, placed, 1);
                placed.Charge = 2;
                active.Player.EnterLand(3, forceTapped: false);
                active.Player.EnterLand(4, forceTapped: false);

                GoldfishCombat.Attack(active.Player);

                Assert.Same(placed, active.Player.Board[0]);
                Assert.Equal(green ? 7 : 4, placed.Power);
                Assert.Equal(green ? 7 : 4, GoldfishEffects.Toughness(active.Player, placed));
                Assert.Equal(1, placed.PowerCounters);
                Assert.Equal(2, placed.Charge);
                Assert.False(placed.Tapped);
                Assert.True(placed.Card.HasVigilance);
                Assert.Equal(green ? 2 : 0, otherLegendary.TemporaryPower);
                Assert.Equal(green ? 2 : 0, otherLegendary.TemporaryToughness);
                Assert.Equal(green, otherLegendary.HasTrample);
                Assert.Equal(0, otherCreature.TemporaryPower);
                Assert.False(otherCreature.HasTrample);
                Assert.Equal(green ? 2 : 0, active.Player.Board.Count(permanent => permanent.Land && permanent.Tapped));
            }
            else if (game.Turn == 2)
            {
                Assert.Equal(green ? 7 : 4, traveler!.Power);
                Assert.Equal(0, ally!.TemporaryPower);
                Assert.False(ally.HasTrample);
            }
            else if (active.Position == 2 && active.OwnTurns == 2)
            {
                checkedReversion = true;
                Assert.Same(casal, traveler!.Card);
                Assert.Equal(4, traveler.Power);
                Assert.Equal(4, GoldfishEffects.Toughness(active.Player, traveler));
                Assert.Equal(2, active.Player.Board.Count(permanent => permanent.Land));
            }
        });

        Assert.True(checkedReversion);
    }

    /// <summary>Verifies lethal damage is assigned to the blocker before excess damage and commander damage reach the player.</summary>
    [Theory]
    [InlineData("Trample", false)]
    [InlineData("Flying, trample", true)]
    public void Attack_TrampleSpillsPastALegalBlockAndCountsOnlyPlayerDamage(string keywords, bool includeReach)
    {
        GoldfishCard attacker = ReadCreature("Trampler", $"{keywords}, lifelink", 5, 5);
        GoldfishCard blocker = ReadCreature("Blocker", includeReach ? "Reach" : "", 2, 2);
        var decks = TableTestDecks.Create();
        decks[2] = Deck([attacker], []);
        decks[0] = Deck([Blank], [blocker]);
        TableGame game = Game(decks);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Place(active, 0);
            TableGame.Seat defender = game.Seats[0];
            defender.Life = 5;
            Permanent blocking = Place(defender, 1);

            GoldfishCombat.Attack(active.Player);

            Assert.True(blocking.Removed);
            Assert.Equal(2, defender.Life);
            Assert.Equal(45, active.Life);
            Assert.Equal(3, defender.CommanderDamage![(active.Position, 0)]);
        });
    }

    /// <summary>Checks that poison depends on damage that actually reaches the defending player.</summary>
    [Fact]
    public void Attack_InfectAndToxicUseOnlyTrampledPlayerDamage()
    {
        GoldfishCard attacker = ReadCreature("Poison trampler", "Trample, infect, toxic 2", 7, 7);
        GoldfishCard blocker = ReadCreature("Blocker", "", 3, 3);
        var decks = TableTestDecks.Create();
        decks[2] = Deck([attacker], []);
        decks[0] = Deck([Blank], [blocker]);
        TableGame game = Game(decks);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Place(active, 0);
            TableGame.Seat defender = game.Seats[0];
            defender.Poison = 3;
            Permanent blocking = Place(defender, 1);

            GoldfishCombat.Attack(active.Player);

            Assert.True(blocking.Removed);
            Assert.Equal(3, -blocking.PowerCounters);
            Assert.Equal(9, defender.Poison);
            Assert.Equal(40, defender.Life);
            Assert.Equal(4, defender.CommanderDamage![(active.Position, 0)]);
        });
    }

    /// <summary>Builds a creature profile from supplied Oracle text and printed stats.</summary>
    private static GoldfishCard ReadCreature(string name, string oracle, int power, int toughness) =>
        Profile(Card(name, "Creature", oracle, "{2}{G}", 3) with { Power = power.ToString(), Toughness = toughness.ToString() })
            .Library.First(card => card.Name == name);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_Casal_SearchesOnceForATappedForestBeforeAttacking(bool stack)
    {
        var forest = Land with { Name = "Forest", IsBasicLand = true, LandMana = new Mana(ManaColor.Green, 1), LandTypes = ManaColor.Green };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Casal(), Island, forest, Blank, Blank, Blank, Blank, Island, forest, forest]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = active.Player;
            Assert.True(player.Cast(1, free: true));
            var fetched = Assert.Single(player.Board, p => p.Land);
            Assert.Equal("Forest", fetched.Card.Name);
            Assert.True(fetched.Tapped);
            player.EnterLand(2, forceTapped: false);
            player.EnterLand(3, forceTapped: false);
            var source = Assert.Single(player.Board, p => p.Id == 1);
            source.TemporaryHaste = true;
            GoldfishCombat.Attack(player);
            Assert.Equal(6, source.Power);
            Assert.Equal(3, player.Board.Count(p => p.Land));
            Assert.Null(pilot?.StopReason);
            ran = true;
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    public void Attack_RenamedOrDisabledRule_UsesPrintedFacesAndCost(bool stack, bool disabled, bool stale)
    {
        var card = Casal(alternate: !disabled && !stale, disabled, stale);
        var ally = Body("Legend", 2, 2) with { IsLegendary = true };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([card], [ally, Island,
            Land with { LandMana = new Mana(ManaColor.Green, 1), LandTypes = ManaColor.Green }]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var actor = Place(active, 0);
            var friend = Place(active, 1);
            active.Player.EnterLand(2, forceTapped: false);
            if (disabled || stale)
            {
                active.Player.EnterLand(3, forceTapped: false);
            }
            GoldfishCombat.Attack(active.Player);
            Assert.Equal(disabled || stale ? 3 : 5, actor.Power);
            Assert.Equal(disabled || stale ? 0 : 1, friend.TemporaryPower);
            Assert.Equal(!disabled && !stale, friend.HasTrample);
            Assert.All(active.Player.Board.Where(p => p.Land), p => Assert.Equal(!disabled && !stale, p.Tapped));
            Assert.Null(pilot?.StopReason);
            ran = true;
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Attack_Stack_OffersPriorityBeforePaymentAndBeforeTeamBonus(bool removeBefore, bool removeAfter)
    {
        var card = Casal();
        var decks = TableTestDecks.Create();
        decks[0] = Deck([card], [Body("Legend", 2, 2) with { IsLegendary = true },
            Island, Land with { LandMana = new Mana(ManaColor.Green, 1), LandTypes = ManaColor.Green }]);
        Permanent? actor = null;
        Permanent? ally = null;
        TableGame.Seat? owner = null;
        bool sawPayment = false;
        bool sawBonus = false;
        bool sawUpkeep = false;
        GoldfishStackPilot pilot = null!;
        pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (actor is null || ally is null || owner is null || pilot.Depth != 1)
                {
                    return;
                }

                if (pilot.CurrentStep == GoldfishStackPilot.TurnStep.DeclareAttackers)
                {
                    if (!sawPayment)
                    {
                        sawPayment = true;
                        Assert.All(owner.Player.Board.Where(p => p.Land), p => Assert.False(p.Tapped));
                        Assert.Same(card, actor.Card);
                        if (removeBefore)
                        {
                            owner.Player.RemoveFromBoard(actor);
                        }
                    }
                    else if (!sawBonus && actor.Power == 6)
                    {
                        sawBonus = true;
                        Assert.Equal(0, ally.TemporaryPower);
                        Assert.All(owner.Player.Board.Where(p => p.Land), p => Assert.True(p.Tapped));
                        if (removeAfter)
                        {
                            owner.Player.RemoveFromBoard(actor);
                        }
                    }
                }
                else if (pilot.CurrentStep == GoldfishStackPilot.TurnStep.Upkeep && owner.OwnTurns == 2 && !sawUpkeep)
                {
                    Assert.Equal(6, actor.Power);
                    sawUpkeep = true;
                }
            },
        };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                owner = active;
                actor = Place(active, 0);
                ally = Place(active, 1);
                active.Player.EnterLand(2, forceTapped: false);
                active.Player.EnterLand(3, forceTapped: false);
                GoldfishCombat.Attack(active.Player);
                Assert.True(sawPayment);
                Assert.Equal(!removeBefore, sawBonus);
                Assert.Equal(removeBefore ? 0 : 2, ally.TemporaryPower);
                Assert.Equal(removeBefore ? 0 : 2, active.Player.Board.Count(p => p.Land && p.Tapped));
            }
            if (game.Turn == 5 && !removeBefore && !removeAfter)
            {
                Assert.True(sawUpkeep);
                Assert.Same(card, actor!.Card);
                Assert.Equal(0, ally!.TemporaryPower);
            }
        });
        Assert.Equal(!removeBefore && !removeAfter, sawUpkeep);
        Assert.Null(pilot.StopReason);
    }

    [Fact]
    public void Read_AttackCostMismatch_IsRejected() =>
        Assert.Throws<InvalidDataException>(() => Casal(alternate: true, invalidCost: true));

    [Theory]
    [InlineData(null, true)]
    [InlineData("modal_dfc", false)]
    public void Read_FacesWithoutLayout_ChecksTransformCompatibility(string? layout, bool bound) =>
        Assert.Equal(bound, Casal(layout: layout).AttackTransform is not null);

    private const string Hero = "Neris, Trail Guide";
    private const string Herald = "Neris, Tide Herald";
    private const string Attack = "Whenever Neris attacks, you may pay {U}. If you do, transform her.";
    private const string Award = "When this creature transforms into Neris, Tide Herald, other creatures you control get +3/+3 and gain double strike and hexproof until end of turn.";
    private const string Return = "At the beginning of your upkeep, transform Neris.";

    private static string GrantRule(bool reverse) => $$"""
        {"card":"{{Hero}} // {{Herald}}","note":"An attacking creature can transform and inspire all its allies.","attackTransform":{
          "front":["Vigilance","{{Attack}}"],"frontPower":2,"frontToughness":3,
          "back":["{{Award}}"{{(reverse ? ",\"" + Return + "\"" : "")}}],"backPower":4,"backToughness":5,
          "onAttack":{"cost":"{U}","optional":true,"action":"transform"},
          "onTransform":{"recipients":"otherCreatures","bonus":3,"grant":["doubleStrike","hexproof"],"until":"endOfTurn"}
          {{(reverse ? ",\"onUpkeep\":{\"action\":\"transform\"}" : "")}}
        }
        }
        """;

    private static GoldfishCard ReadGrant(bool reverse = false, bool stale = false, string keywords = "Vigilance",
        string? producedMana = null)
    {
        const string Type = "Legendary Creature — Wizard";
        var raw = Card(Hero + " // " + Herald, Type + " // " + Type, "", "{1}{U}", 2) with
        {
            ProducedMana = producedMana is null ? null : [producedMana],
            Layout = "transform",
            CardFaces =
            [
                new ScryfallFaceData { Name = Hero, TypeLine = Type, OracleText = keywords + "\n" + Attack, ManaCost = "{1}{U}", Power = "2", Toughness = "3" },
                new ScryfallFaceData { Name = Herald, TypeLine = Type, Power = "4", Toughness = "5",
                    OracleText = (stale ? Award.Replace("other creatures", "other legendary creatures") : Award) + (reverse ? "\n" + Return : "") },
            ],
        };
        var rules = GoldfishMerchantTests.LocalRules(GrantRule(reverse).Replace("Vigilance", keywords));
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckFlow.Core.Manabase.DeckCardEntry { Card = raw, Quantity = 1 }], rules);
        return Assert.Single(cards);
    }

    [Theory]
    [InlineData("Flying")]
    [InlineData("Haste")]
    [InlineData("Reach")]
    [InlineData("Menace")]
    [InlineData("Hexproof")]
    [InlineData("Convoke")]
    public void AttackTransform_BackFaceDoesNotInheritFrontCombatKeywords(string keyword)
    {
        var front = ReadGrant(keywords: keyword);
        var back = Assert.IsType<GoldfishCard>(front.AttackTransform?.BackFace);
        Assert.True(HasKeyword(front));
        Assert.False(HasKeyword(back));

        bool HasKeyword(GoldfishCard face) => keyword switch
        {
            "Flying" => face.HasFlying,
            "Haste" => face.HasHaste,
            "Reach" => face.HasReach,
            "Menace" => face.HasOtherEvasion,
            "Convoke" => face.HasConvoke,
            _ => face.HasBoardProtection,
        };
    }

    [Theory]
    [InlineData("You have hexproof.", null)]
    [InlineData("{T}: Add {G}.", "G")]
    [InlineData("Creatures your opponents control enter tapped.", null)]
    public void AttackTransform_OnlyDisplayedFaceSuppliesPermanentAbilities(string text, string? mana)
    {
        var front = ReadGrant(reverse: true, keywords: text, producedMana: mana);
        var decks = TableTestDecks.Create();
        decks[2] = Deck([front], []);
        decks[0] = Deck([Blank], [Body("First", 1, 1), Body("Second", 1, 1), Body("Last", 1, 1)]);
        var game = Game(decks);
        var owner = game.Seats[2];
        var player = owner.Player;
        var rival = game.Seats[0].Player;
        var actor = Place(owner, 0);
        actor.TemporaryHaste = true;

        void CheckFace(bool hasAbility, int entrant)
        {
            Assert.True(player.IsCommander(actor.Id));
            Assert.True(player.CommanderInPlay[actor.Id]);
            Assert.True(actor.Card.IsLegendary);
            Assert.True(actor.Card.IsCreature);
            Assert.Equal(CardType.Creature, actor.Card.Types);
            Assert.Equal(front.ManaValue, actor.Card.ManaValue);
            Assert.Equal(ManaColor.Blue, actor.Card.CreatureColors);
            Assert.Equal(ManaColor.Blue, actor.Card.PermanentColors);
            Assert.Equal(hasAbility && text == "You have hexproof.", player.HasPlayerHexproof);
            Assert.Equal(hasAbility && mana is not null ? 1 : 0, player.Mana.Available);
            rival.Resolve(entrant);
            Assert.Equal(hasAbility && text == "Creatures your opponents control enter tapped.",
                rival.Board.Single(piece => piece.Id == entrant).Tapped);
        }

        CheckFace(true, 1);
        actor.SetFace(front.AttackTransform!.BackFace);
        Assert.Equal(Herald, actor.Card.Name);
        CheckFace(false, 2);
        actor.SetFace(null);
        Assert.Same(front, actor.Card);
        CheckFace(true, 3);
    }

    private static (GoldfishPlayer Player, Permanent Source, Permanent Ally) SoloGrant()
    {
        var hero = ReadGrant(reverse: true);
        var ally = Body("Scout", 2, 2);
        var game = new GoldfishGame(Deck([Blank], [hero, ally]), null, 1, 0, null, useStack: true);
        var player = game.Player!;
        var source = new Permanent(hero, 1, -1, false, false, 2);
        var scout = new Permanent(ally, 2, -1, false, false, 2);
        player.Board.AddRange([source, scout]);
        player.Mana.Float(new Mana(ManaColor.Blue, 1));
        return (player, source, scout);
    }

    [Fact]
    public void AttackTransform_SoloAttackAndUpkeepWaitForTriggerWindow()
    {
        var (player, source, ally) = SoloGrant();
        var queue = player.SoloTriggers!;
        using (queue.DeferUntilRuleCompletes())
        {
            player.FireAttackTriggers(source);
            Assert.False(source.TransformedOnAttack);
            Assert.Equal(1, player.Mana.Available);
            Assert.False(ally.TemporaryDoubleStrike);
        }

        Assert.True(source.TransformedOnAttack);
        Assert.True(ally.TemporaryDoubleStrike);
        Assert.Equal(0, player.Mana.Available);
        player.EndTurnState();
        using (queue.DeferUntilRuleCompletes())
        {
            player.StartOwnTurn();
            Assert.True(source.TransformedOnAttack);
        }
        Assert.False(source.TransformedOnAttack);
        Assert.False(ally.TemporaryDoubleStrike);
    }

    [Fact]
    public void AttackTransform_SoloUpkeepDefersReturnOnAnotherTurn()
    {
        var (player, source, _) = SoloGrant();
        source.SetFace(source.Card.AttackTransform!.BackFace);
        using (player.SoloTriggers!.DeferUntilRuleCompletes())
        {
            player.StartOwnTurn();
            Assert.True(source.TransformedOnAttack);
        }
        Assert.False(source.TransformedOnAttack);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void AttackTransform_SoloBonusNeedsItsOwnTriggerBudget(int remaining, bool transforms)
    {
        var (player, source, ally) = SoloGrant();
        player.Fire(Trigger.CardDrawn, GoldfishTriggerQueue.Limit - remaining);
        player.FireAttackTriggers(source);
        Assert.Equal(transforms, source.TransformedOnAttack);
        Assert.Equal(transforms ? 0 : 1, player.Mana.Available);
        Assert.False(ally.TemporaryDoubleStrike);
        Assert.Equal("Trigger limit", Assert.IsType<GoldfishGame>(player.Driver).StackStopReason);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AttackTransform_GrantsAllOtherCreaturesUntilCleanupAndUsesPrintedUpkeep(bool stack, bool reverse)
    {
        var card = ReadGrant(reverse);
        var decks = TableTestDecks.Create();
        decks[0] = Deck([card], [Body("Scout", 2, 2), Body("Legend", 2, 2) with { IsLegendary = true }, Island]);
        Permanent? actor = null;
        Permanent? scout = null;
        TableGame.Seat? owner = null;
        bool beforeGrant = false;
        bool beforeReversal = false;
        bool checkedNextTurn = false;
        GoldfishStackPilot? pilot = null;
        if (stack)
        {
            pilot = new GoldfishStackPilot
            {
                UseCardModels = true,
                BeforePriority = _ =>
                {
                    if (pilot!.Depth != 1 || owner is null || actor?.Card.Name != Herald)
                    {
                        return;
                    }
                    if (pilot.CurrentStep == GoldfishStackPilot.TurnStep.DeclareAttackers)
                    {
                        beforeGrant = true;
                        Assert.False(scout!.TemporaryDoubleStrike);
                        Assert.True(Assert.Single(owner.Player.Board, p => p.Land).Tapped);
                    }
                    if (pilot.CurrentStep == GoldfishStackPilot.TurnStep.Upkeep && owner.OwnTurns == 2)
                    {
                        beforeReversal = true;
                    }
                },
            };
        }
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                owner = active;
                actor = Place(active, 0);
                scout = Place(active, 1);
                var legend = Place(active, 2);
                scout.TemporaryTrample = true;
                scout.TemporaryPower = 1;
                active.Player.EnterLand(3, forceTapped: false);

                GoldfishCombat.Attack(active.Player);

                Assert.Equal(Herald, actor.Card.Name);
                Assert.False(actor.Card.HasVigilance);
                Assert.False(actor.TemporaryDoubleStrike);
                Assert.False(actor.TemporaryHexproof);
                Assert.Equal(0, actor.TemporaryPower);
                Assert.Equal(4, scout.TemporaryPower);
                Assert.True(scout.HasTrample);
                Assert.Equal(3, legend.TemporaryPower);
                Assert.False(legend.HasTrample);
                foreach (var ally in new[] { scout, legend })
                {
                    Assert.Equal(3, ally.TemporaryToughness);
                    Assert.True(ally.TemporaryDoubleStrike);
                    Assert.True(ally.TemporaryHexproof);
                }
            }
            else if (game.Turn == 2)
            {
                Assert.Equal(0, scout!.TemporaryPower);
                Assert.Equal(0, scout.TemporaryToughness);
                Assert.False(scout.TemporaryDoubleStrike);
                Assert.False(scout.TemporaryHexproof);
                Assert.False(scout.HasTrample);
            }
            else if (game.Turn == 5)
            {
                Assert.Equal(reverse ? card.Name : Herald, actor!.Card.Name);
                checkedNextTurn = true;
            }
        });
        Assert.Equal(stack, beforeGrant);
        Assert.Equal(stack && reverse, beforeReversal);
        Assert.True(checkedNextTurn);
        Assert.Null(pilot?.StopReason);
    }

    [Theory]
    [InlineData("otherCreatures", "otherLegendaryCreatures")]
    [InlineData("doubleStrike", "haste")]
    [InlineData("doubleStrike", "hexproof")]
    [InlineData("doubleStrike", "flying")]
    [InlineData("\"bonus\":3", "\"bonus\":2")]
    [InlineData("\"cost\":\"{U}\"", "\"cost\":\"{R}\"")]
    [InlineData("endOfTurn", "nextTurn")]
    [InlineData("onUpkeep", "onEndStep")]
    public void Read_AttackTransformRejectsContradictoryOrUnsupportedData(string find, string replacement) =>
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules(GrantRule(true).Replace(find, replacement)));

    [Fact]
    public void Read_AttackTransformRejectsStaleReverseAndUnexpectedReturn()
    {
        Assert.Throws<InvalidDataException>(() => ReadGrant(stale: true));
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules(GrantRule(true).Replace(",\"" + Return + "\"", "")));
    }

    [Fact]
    public void Read_AttackTransformAcceptsLegacyLocalCopyOfBundledRule()
    {
        var original = Casal().AttackTransform;
        var replacement = Casal(legacy: true).AttackTransform;
        Assert.NotNull(original);
        Assert.NotNull(replacement);
        Assert.True(original.SameFaces(replacement));
    }

    private static GoldfishCard Casal(bool alternate = false, bool disabled = false, bool stale = false,
        bool invalidCost = false, string? layout = "transform", bool legacy = false)
    {
        string front = alternate ? "Mira, Ranger" : "Casal, Lurkwood Pathfinder";
        string back = alternate ? "Mira, Moon Stag" : "Casal, Pathbreaker Owlbear";
        string shortName = alternate ? "Mira" : "Casal";
        string cost = alternate ? "{U}" : "{1}{G}";
        const string frontType = "Legendary Creature — Tiefling Druid";
        string backType = alternate ? "Legendary Creature — Elk" : "Legendary Creature — Bird Bear";
        string search = $"When {shortName} enters, search your library for a Forest card, put it onto the battlefield tapped, then shuffle.";
        string attack = $"Whenever {shortName} attacks, you may pay {cost}. If you do, transform her.";
        int bonus = alternate ? 1 : 2;
        string transform = $"When this creature transforms into {back}, other legendary creatures you control get +{bonus}/+{bonus} and gain trample until end of turn.";
        string upkeep = $"At the beginning of your upkeep, transform {shortName}.";
        string frontText = $"Vigilance\n{search}\n{attack}";
        string backText = $"Vigilance, trample\n{transform}\n{upkeep}";
        string name = front + " // " + back;
        var raw = Card(name, frontType + " // " + backType, "", "{3}{G}", 4) with
        {
            Layout = layout,
            CardFaces =
            [
                new ScryfallFaceData { Name = front, TypeLine = frontType, OracleText = frontText, ManaCost = "{3}{G}", Power = "3", Toughness = "3" },
                new ScryfallFaceData { Name = back, TypeLine = backType, OracleText = backText,
                    Power = stale ? "7" : alternate ? "5" : "6", Toughness = "6" },
            ],
        };
        var rules = disabled ? GoldfishMerchantTests.LocalRules($$"""{"card":"{{name}}","enabled":false}""")
            : alternate || legacy ? GoldfishMerchantTests.LocalRules($$"""
                {"card":"{{name}}","note":"Transform and encourage legends.","attackTransform":{
                  "front":["Vigilance","{{search}}","{{attack}}"],"frontPower":3,"frontToughness":3,
                  "back":["Vigilance, trample","{{transform}}","{{upkeep}}"],"backPower":{{(alternate ? 5 : 6)}},"backToughness":6,
                  "cost":"{{(invalidCost ? "{R}" : cost)}}","otherLegendaryBonus":{{bonus}},"grant":"trample","until":"endOfTurn"
                }
                }
                """) : GoldfishCardRules.Default;
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckFlow.Core.Manabase.DeckCardEntry { Card = raw, Quantity = 1 }], rules);
        return Assert.Single(cards);
    }

    /// <summary>Places a profiled creature on the battlefield and returns its combat permanent.</summary>
    private static Permanent Place(TableGame.Seat owner, int id)
    {
        GoldfishCard card = owner.Player.Card(id);
        var permanent = new Permanent(card, id, 0, false, false, card.Power);
        owner.Player.Board.Add(permanent);
        if (owner.Player.IsCommander(id))
        {
            owner.Player.CommanderInPlay[id] = true;
        }

        return permanent;
    }
}
