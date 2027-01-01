using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishGraveyardShuffleTests
{
    private const string Ulamog = "Ulamog, the Infinite Gyre";
    private const string Local = "Ruin Giant";
    private const string Shuffle = "When Ulamog is put into a graveyard from anywhere, its owner shuffles their graveyard into their library.";
    internal const string Printed = "When you cast this spell, destroy target permanent.\nIndestructible\nAnnihilator 4 (Whenever this creature attacks, defending player sacrifices four permanents of their choice.)\n" + Shuffle;
    private const string LocalShuffle = "When this card is put into a graveyard from anywhere, its owner shuffles their graveyard into their library.";
    private const string LocalText = "Annihilator 2\n" + LocalShuffle;
    private const string LocalRule = $$"""
        { "card":"Ruin Giant", "note":"Local reshuffler", "abilities":[
          { "line":"Annihilator 2", "requires":"creature", "when":"selfAttack", "kind":"annihilator", "count":2 },
          { "line":"{{LocalShuffle}}", "requires":"creature", "when":"graveyardFromAnywhere", "kind":"shuffleGraveyard" }
        ] }
        """;

    private static GoldfishCard Observer => Creature("Observer", 2,
        new Effect(EffectKind.LifeGain, Trigger.Continuous, 1) { MinimumGraveyardPermanents = 8 });

    [Theory]
    [InlineData(Ulamog, Printed, 4)]
    [InlineData(Local, LocalText, 2)]
    public void Profile_Creature_BindsPrintedAttackAndShuffleWithoutClaimingCast(string name, string oracle, int count)
    {
        var card = Read(name, oracle, Rules(name));
        Assert.True(card.PrintedAbilitiesBound);
        Assert.Equal(count, Assert.Single(card.Effects, effect => effect.Trigger == Trigger.SelfAttack).Amount);
        Assert.False(card.Lines[^1].NeedsReading);
        Assert.False(card.Lines[^2].NeedsReading);
        Assert.Single(card.Effects, effect => effect.Kind == EffectKind.ShuffleGraveyard);
        Assert.Equal(name == Ulamog ? 3 : 2, card.Effects.Count);
        if (name == Ulamog)
        {
            Assert.Single(card.Effects, effect => effect.Kind == EffectKind.CombatIndestructible);
            Assert.DoesNotContain(0, card.EffectLineIndexes);
            Assert.Equal(Read(Ulamog, Printed, Rules(Ulamog, disabled: true)).Lines[0].Status, card.Lines[0].Status);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Profile_WrongSourceType_DoesNotGainCreatureTriggersFromName(bool sparse)
    {
        var rules = Rules(Ulamog);
        var source = sparse
            ? Blank with { Name = Ulamog, Types = CardType.Artifact, IsPermanent = true }
            : Read(Ulamog, Printed, rules, "Artifact");
        var player = Open(rules, source, Land, Observer);
        Assert.False(player.Card(1).ShufflesGraveyard);
        Assert.DoesNotContain(player.Card(1).Effects, effect => effect.Kind == EffectKind.Annihilator);
        player.DiscardCard(2);
        player.DiscardCard(1);
        Assert.Equal([2, 1], player.Graveyard);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Discard_ShuffleIncludesEarlierCards_AndDisableKeepsThemInGraveyard(bool disabled)
    {
        var rules = Rules(Ulamog, disabled);
        var player = Open(rules, Read(Ulamog, Printed, rules), Land, Blank, Observer);
        int initial = player.Library.Length;
        player.DiscardCard(2);
        player.DiscardCard(3);
        player.DiscardCard(1);
        Assert.Equal(initial + (disabled ? 0 : 3), player.Library.Length);
        for (int id = 1; id <= 3; id++)
        {
            Assert.Equal(disabled, player.Graveyard.Contains(id));
            Assert.Equal(disabled ? 0 : 1, player.Library.ToArray().Count(slot => slot == id));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Mill_WholeSimultaneousBatch_ReturnsEveryCardExactlyOnce(bool first)
    {
        var rules = Rules(Local);
        var card = Read(Local, LocalText, rules);
        var player = Open(rules, [.. Enumerable.Repeat(Blank, 7), first ? card : Land, .. Enumerable.Repeat(Land, 8), first ? Land : card]);
        var original = player.Library.ToArray().Order().ToArray();
        player.MillFromTop(10);
        Assert.Equal(original, player.Library.ToArray().Order().ToArray());
        Assert.Empty(player.Graveyard);
        for (int i = 0; i < 3; i++)
        {
            player.MillFromTop(player.Library.Length, comboSource: 2);
            Assert.Null(player.MillComboSource);
            Assert.Equal(original, player.Library.ToArray().Order().ToArray());
            Assert.False(player.HasDescend(8));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Resolve_PilotShuffle_UsesCurrentGraveyardEvenIfSourceMoves(int recovered)
    {
        var rules = Rules(Local);
        var card = Read(Local, LocalText, rules);
        var decks = Create();
        decks[0] = Deck([Blank], [card, Land]) with { CardRules = rules };
        Action? respond = null;
        var pilot = new GoldfishStackPilot { UseCardModels = true, BeforePriority = _ => respond?.Invoke() };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], Script(), stackPilot: pilot);
        bool responded = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = active.Player;
            int initial = player.Library.Length;
            player.DiscardCard(2);
            player.DiscardCard(1);
            Assert.Equal(2, player.Graveyard.Count);
            respond = () =>
            {
                respond = null;
                responded = true;
                Assert.Equal(initial, player.Library.Length);
                Assert.True(player.TakeFromGraveyard(recovered));
                player.Hand.Add(recovered);
            };
            pilot.FinishModelAction();
            Assert.True(responded);
            Assert.Contains(recovered, player.Hand);
            Assert.Empty(player.Graveyard);
            Assert.DoesNotContain(recovered, player.Library.ToArray());
            Assert.Single(player.Library.ToArray(), id => id == 3 - recovered);
            Assert.Equal(initial + 1, player.Library.Length);
        });
        Assert.True(responded);
    }

    [Theory]
    [InlineData(false, Ulamog, false, 4)]
    [InlineData(true, Ulamog, false, 4)]
    [InlineData(false, Local, false, 2)]
    [InlineData(true, Local, false, 2)]
    [InlineData(false, Ulamog, true, 0)]
    public void Attack_UsesDeclaredDefender_AndTriggerSurvivesRemovingAttacker(bool stack, string name, bool disabled, int count)
    {
        var rules = Rules(name, disabled);
        var card = Read(name, name == Ulamog ? Printed : LocalText, rules);
        var decks = Create();
        decks[0] = Deck([Blank], [card]) with { CardRules = rules };
        decks[2] = Deck([Observer], Enumerable.Range(1, 5).Select(i => Spell("Relic " + i, i) with
        {
            Types = CardType.Artifact,
            IsPermanent = true,
        }).ToArray());
        Action? respond = null;
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true, BeforePriority = _ => respond?.Invoke() } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], Script(), stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            ran = true;
            var player = active.Player;
            var rival = game.Seats[1];
            var defender = game.Seats[2];
            defender.Life = 1;
            AddCreature(rival, Creature("Threat", 12));
            for (int id = 1; id <= 5; id++)
            {
                Assert.True(defender.Player.Hand.Remove(id));
                defender.Player.Resolve(id);
            }
            Assert.Same(rival, game.OpponentWithHighestThreat(active));
            Assert.True(player.Hand.Remove(1));
            player.Resolve(1);
            var attacker = Assert.Single(player.Board);
            Assert.Equal(5, defender.Player.Board.Count);
            bool answered = false;
            respond = () =>
            {
                respond = null;
                answered = true;
                Assert.Equal(5, defender.Player.Board.Count);
                player.ReturnToHand(attacker);
            };

            if (pilot is null)
            {
                TableCombat.Attack(game, active, [attacker]);
            }
            else
            {
                pilot.AdvanceTurnAction(() => TableCombat.Attack(game, active, [attacker]), GoldfishStackPilot.TurnStep.EndOfCombat);
            }
            respond = null;
            Assert.Equal(stack, answered);
            Assert.Single(rival.Player.Board);
            // Legacy lethal combat clears the defender's remaining battlefield.
            Assert.Equal(Enumerable.Range(1, count), defender.Player.Graveyard.Order());
            if (stack)
            {
                Assert.Equal(Enumerable.Range(count + 1, 5 - count), defender.Player.Board.Select(piece => piece.Id).Order());
            }
            else
            {
                Assert.Equal(TableLossCause.Combat, defender.Loss?.Cause);
            }
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false, "death", true)]
    [InlineData(true, "death", true)]
    [InlineData(false, "countered", true)]
    [InlineData(true, "countered", true)]
    [InlineData(false, "bounce", false)]
    [InlineData(true, "commandZone", false)]
    public void Move_Commander_ShufflesOnGraveyardEntryWithoutLosingCommandZone(bool stack, string movement, bool shuffles)
    {
        var decks = Create();
        decks[0] = Deck([Read(Ulamog, Printed, Rules(Ulamog))], [Land]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], Script(), stackPilot: pilot);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = active.Player;
            player.DiscardCard(1);
            int before = player.Library.Length;
            if (movement == "countered")
            {
                TableGame.FinishAnsweredSpell(player, 0);
            }
            else
            {
                player.Resolve(0);
                var commander = Assert.Single(player.Board);
                if (movement == "bounce")
                {
                    player.ReturnToHand(commander);
                }
                else if (movement == "commandZone")
                {
                    player.RemoveFromBoard(commander);
                }
                else
                {
                    player.Remove(commander);
                }
            }
            Assert.DoesNotContain(0, player.Graveyard);
            if (stack)
            {
                Assert.Contains(1, player.Graveyard);
                pilot!.FinishModelAction();
            }
            Assert.DoesNotContain(0, player.Library.ToArray());
            Assert.DoesNotContain(0, player.Hand);
            Assert.Equal(before + (shuffles ? 1 : 0), player.Library.Length);
            Assert.Equal(shuffles, player.Library.Contains(1));
            Assert.Equal(!shuffles, player.Graveyard.Contains(1));
        });
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    public void Attack_PooledAndTrackedResources_NotifyEachListenerBeforeTheBatchLeaves(bool stack, bool tracked, bool mixed)
    {
        var watcher = Spell("Observer", 6) with
        {
            IsPermanent = true,
            Types = CardType.Artifact,
            Effects = [
                new Effect(EffectKind.LifeGain, Trigger.TokenSacrificed, 1),
                new Effect(EffectKind.LifeGain, Trigger.ClueSacrificed, 2),
                new Effect(EffectKind.LifeGain, Trigger.TokenSacrificed, 4) { TokenType = GoldfishTokenType.Food },
                new Effect(EffectKind.LifeGain, Trigger.TokenSacrificed, 8) { TokenType = GoldfishTokenType.Blood },
                new Effect(EffectKind.LifeGain, Trigger.TokenSacrificed, 16) { TokenType = GoldfishTokenType.Treasure },
            ],
        };
        var food = Spell("Bread", 2) with { IsPermanent = true, Types = CardType.Artifact, Subtypes = ["Food"] };
        var decks = Create();
        decks[0] = Deck([Blank], [Read(Ulamog, Printed, Rules(Ulamog))]);
        decks[1] = Deck([Blank], [watcher, food]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], Script(), stackPilot: pilot);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            Assert.True(active.Player.Hand.Remove(1));
            active.Player.Resolve(1);
            var defender = game.Seats[1];
            var player = defender.Player;
            Assert.True(player.Hand.Remove(1));
            player.Resolve(1);
            player.MakeTokens(GoldfishTokenType.Clue, 1, tapped: tracked);
            player.MakeTokens(GoldfishTokenType.Food, 1, tapped: tracked);
            if (mixed)
            {
                Assert.True(player.Hand.Remove(2));
                player.Resolve(2);
            }
            else
            {
                player.MakeTokens(GoldfishTokenType.Blood, 1, tapped: tracked);
                player.MakeTokens(GoldfishTokenType.Treasure, 1, tapped: tracked);
            }
            Assert.Equal(tracked ? (mixed ? 2 : 4) : 0, player.Board.Count(piece => piece.ResourceToken is not null));
            double before = defender.Life;
            active.Player.FireAttackTriggers(Assert.Single(active.Player.Board), defender.Position);
            pilot?.FinishModelAction();
            // Mixed sacrifices are two tokens, a real Food, and the listener itself.
            Assert.Equal(before + (mixed ? 12 : 34), defender.Life);
            Assert.Equal(mixed ? 0 : 1, player.Board.Count);
            Assert.All(Enum.GetValues<GoldfishTokenType>(), type => Assert.Equal(0, player.ResourceTokenCount(type)));
        });
    }

    [Fact]
    public void Surveil_SevenPermanents_KeepsLocalReshufflerAndBuriesEighthPermanent()
    {
        var rules = Rules(Local);
        var player = Open(rules, [.. Enumerable.Repeat(Land, 7), Read(Local, LocalText, rules), Land, Observer]);
        for (int id = 1; id <= 7; id++)
        {
            player.DiscardCard(id);
        }
        player.SurveilThenDraw(2, 3);
        Assert.Contains(8, player.Hand);
        Assert.Contains(9, player.Graveyard);
        Assert.True(player.HasDescend(8));
    }

    [Fact]
    public void PrepareDescendDraw_ReshufflerIsNotAUsablePermanentDiscard()
    {
        var rules = Rules(Local);
        var source = Profile(Card("Skirge Familiar", "Creature", "Discard a card: Add {B}.")).Library[0];
        var player = Open(rules, [Observer, source, Read(Local, LocalText, rules), .. Enumerable.Repeat(Land, 8)]);
        Assert.True(player.Hand.Remove(1));
        Assert.True(player.Hand.Remove(2));
        player.Resolve(1);
        player.Resolve(2);
        player.Draw(3);
        for (int id = 4; id <= 10; id++)
        {
            player.DiscardCard(id);
        }
        player.Mana.PrepareDescendDraw();
        Assert.Equal(0, player.DiscardManaActivations);
        player.Draw(1);
        player.Mana.PrepareDescendDraw();
        Assert.Equal(1, player.DiscardManaActivations);
        Assert.Contains(3, player.Hand);
        Assert.True(player.HasDescend(8));
    }

    [Fact]
    public void Load_IncoherentPrintedAbilities_RejectsDefinitionOrCard()
    {
        Assert.Throws<InvalidDataException>(() => LocalRules(LocalRule.Replace("\"count\":2", "\"count\":3")));
        Assert.Throws<InvalidDataException>(() => LocalRules(LocalRule.Replace("this card", "another card")));
        var rules = Rules(Local);
        Assert.Throws<InvalidDataException>(() => Read(Local, LocalText.Replace("Annihilator 2", "Annihilator 4"), rules));
        Assert.Throws<InvalidDataException>(() => Read(Local, LocalText, rules, "Artifact"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void MillAltar_BoundShuffleInLibraryOrOnBoard_ResolvesOrdinaryMill(bool stack, bool deployed)
    {
        var decks = TableTestDecks.Create();
        var card = Read(Ulamog, Printed, Rules(Ulamog));
        decks[1] = Deck([Blank], [card, Land, Land, Land, Land, Land, Land, Land, Land, Land]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], Script(), stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            ran = true;
            var player = game.Seats[1].Player;
            player.DiscardCard(2);
            Assert.True(player.Hand.Remove(1));
            if (deployed)
            {
                player.Resolve(1);
            }
            else
            {
                player.PutOnTop(1);
            }
            int before = player.Library.Length;
            void Mill() => active.Player.Driver.MillAltarOpponents(1);
            if (pilot is null)
            {
                Mill();
            }
            else
            {
                pilot.AdvanceTurnAction(Mill);
            }
            Assert.Equal(before + (deployed ? -1 : 1), player.Library.Length);
            Assert.Equal(deployed ? 2 : 0, player.Graveyard.Count);
        });
        Assert.True(ran);
    }

    [Fact]
    public void Die_BatchWithReturningCreature_LeavesReturnedCardOutOfLibrary()
    {
        var returning = Read("Enduring Tenacity", GoldfishLifePayoffTests.Tenacity, Rules(Ulamog), "Enchantment Creature");
        var player = Open(Rules(Ulamog), Read(Ulamog, Printed, Rules(Ulamog)), returning);
        for (int id = 1; id <= 2; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.Resolve(id);
        }
        player.PutInGraveyard(player.Board.ToArray());
        var back = Assert.Single(player.Board);
        Assert.Equal(2, back.Id);
        Assert.False(back.Creature);
        Assert.DoesNotContain(2, player.Library.ToArray());
        Assert.Contains(1, player.Library.ToArray());
    }

    private static GoldfishCardRules Rules(string name, bool disabled = false) =>
        disabled ? LocalRules($$"""{"card":"{{name}}","enabled":false}""")
            : name == Local ? LocalRules(LocalRule) : GoldfishCardRules.Default;

    private static GoldfishCard Read(string name, string oracle, GoldfishCardRules rules, string type = "Legendary Creature — Eldrazi")
    {
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = Card(name, type, oracle, "{11}", 11) with { Power = "10", Toughness = "10" }, Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return Assert.Single(deck.Library, candidate => candidate.Name == name);
    }

    private static GoldfishScript Script() => new() { KeepOpeningHand = true, KeepDeckOrder = true };

    private static GoldfishPlayer Open(GoldfishCardRules rules, params GoldfishCard[] cards)
    {
        var deck = Deck([Blank], cards) with { CardRules = rules };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), Script()).Player!;
        player.Open();
        return player;
    }
}
