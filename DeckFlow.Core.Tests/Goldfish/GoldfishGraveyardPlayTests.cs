using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishGraveyardPlayTests
{
    private const string Tablet = "Tablet of Discovery";
    private const string TabletLine = "When this artifact enters, mill a card. You may play that card this turn.";
    private const string TabletText = TabletLine + " (To mill a card, put the top card of your library into your graveyard.)"
        + "\n{T}: Add {R}.\n{T}: Add {R}{R}. Spend this mana only to cast instant and sorcery spells.";
    private const string Lurrus = "Lurrus of the Dream-Den";
    private const string LurrusLine = "Once during each of your turns, you may cast a permanent spell with mana value 2 or less from your graveyard.";
    private const string LurrusText = "Companion — Each permanent card in your starting deck has mana value 2 or less. "
        + "(If this card is your chosen companion, you may put it into your hand from outside the game for {3} as a sorcery.)\nLifelink\n" + LurrusLine;

    private static GoldfishCard Bear(int manaValue) => TableTestDecks.Creature("Recovered bear", 2) with
    {
        ManaValue = manaValue,
        CastingCost = new Cost { Generic = manaValue },
    };

    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    public void Lurrus_UsesDeclaredXForManaValueAndPayment(bool stack, int x)
    {
        var spell = Bear(0) with
        {
            Types = CardType.Artifact | CardType.Creature,
            CounterDamage = TableTestDecks.CounterDamage(true),
            OracleText = TableTestDecks.CounterDamage(true).BoundText!,
            CastingCost = new Cost { HasX = true },
        };
        Run(stack, Read(Lurrus, "Creature", LurrusText), Blank, (game, player) =>
        {
            Assert.True(player.Cast(1, free: true));
            Assert.True(player.Hand.Remove(2));
            player.RecordGraveyardCard(2);
            player.ActivateCardModels();
            var permission = new GoldfishPlayer.GraveyardCastCost(new(2, 0), Assert.Single(player.Board));
            player.Mana.Float(new Mana(ManaColor.Green, 4));
            Assert.False(player.Cast(2, counterX: 2, graveyardCost: permission));
            Assert.False(player.Cast(2, counterX: int.MaxValue, graveyardCost: permission));
            Assert.False(player.Cast(2, counterX: -1, graveyardCost: permission));
            Assert.Equal(4, player.Mana.Available);
            Assert.True(player.Cast(2, counterX: x, graveyardCost: permission));
            Assert.Equal(4 - 2 * x, player.Mana.Available);
        }, second: spell);
    }

    [Theory]
    [InlineData(true, 5)]
    [InlineData(true, 6)]
    [InlineData(false, 5)]
    [InlineData(false, 6)]
    public void Lurrus_ReservesLifeForEntryBeforePayingLife(bool stack, int life)
    {
        var spell = Bear(1) with
        {
            CastingCost = new Cost { Life = 2 },
            Effects = [new Effect(EffectKind.LifeLoss, Trigger.Resolution, 3) { Approximation = new(3, null, 0, 1, null, null) }],
        };
        Run(stack, Read(Lurrus, "Creature", LurrusText), Blank, (game, player) =>
        {
            Assert.True(player.Cast(1, free: true));
            Assert.True(player.Hand.Remove(2));
            player.RecordGraveyardCard(2);
            game.Seats[0].Life = life;
            player.ActivateCardModels();
            Assert.Equal(life == 5, player.Graveyard.Contains(2));
            Assert.Equal(life == 5 ? 5 : 1, game.Seats[0].Life);
        }, second: spell);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Tablet_LandDrawnDuringMainPhasePreservesMilledSpell(bool stack)
    {
        var draw = Spell("Refill", 0) with
        {
            Types = CardType.Sorcery,
            Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 2)],
        };
        var tablet = Read(Tablet, "Artifact", TabletText) with { ManaValue = 0, CastingCost = new Cost() };
        var modal = Bear(8) with { HasLandFace = true, LandMana = Land.LandMana };
        Run(stack, draw, Blank, (game, player) =>
        {
            player.PlayOwnTurn();
            Assert.Equal(9, Assert.Single(player.Board, p => p.Land).Id);
            Assert.Contains(11, player.Graveyard);
        }, ninth: Land, tenth: tablet, eleventh: modal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Tablet_MillRevealsPlayableTopLand(bool stack, bool handLand)
    {
        var top = Bear(2) with { Effects = [new Effect(EffectKind.LandsFromTop, Trigger.Continuous, 0)] };
        var modal = Bear(8) with { HasLandFace = true, LandMana = Land.LandMana };
        Run(stack, top, modal, (game, player) =>
        {
            Assert.True(player.Cast(1, free: true));
            Assert.True(player.Cast(2, free: true));
            Assert.True(player.Policy.PlayLand(temporaryOnly: true));
            Assert.Equal(9, Assert.Single(player.Board, p => p.Land).Id);
            Assert.Contains(8, player.Graveyard);
        }, second: Read(Tablet, "Artifact", TabletText), third: handLand ? Land : Blank, ninth: Land);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Tablet_TwoMillsPreferActualLand(bool stack, bool temporaryOnly)
    {
        var tablet = Read(Tablet, "Artifact", TabletText);
        Run(stack, tablet, Bear(8) with { HasLandFace = true, LandMana = Land.LandMana }, (game, player) =>
        {
            Assert.True(player.Cast(1, free: true));
            Assert.True(player.Cast(2, free: true));
            Assert.True(player.Policy.PlayLand(temporaryOnly));
            Assert.Equal(9, Assert.Single(player.Board, p => p.Land).Id);
        }, second: tablet, ninth: Land);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Tablet_ModalCardYieldsToLandInHand(bool handLand)
    {
        var modal = Bear(1) with { HasLandFace = true, LandMana = Land.LandMana };
        Run(true, Read(Tablet, "Artifact", TabletText), modal, (game, player) =>
        {
            Assert.True(player.Cast(1, free: true));
            Assert.True(player.Policy.PlayLand());
            Assert.Equal(handLand ? 2 : 8, Assert.Single(player.Board, p => p.Land).Id);
        }, second: handLand ? Land : Blank);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Tablet_MillsTheLandAndPermitsAnOrdinaryLandPlay(bool stack, bool local)
    {
        var rules = local ? TabletRules() : GoldfishCardRules.Default;
        var card = Read(local ? "Survey stone" : Tablet, "Artifact", TabletText, rules);
        Run(stack, card, Land, (game, player) =>
        {
            Assert.True(player.Cast(1, free: true));
            Assert.Empty(player.PlayableExile);
            Assert.Equal(8, Assert.Single(player.Graveyard));
            Assert.DoesNotContain(player.Board, p => p.Land);
            player.RemoveFromBoard(Assert.Single(player.Board));
            Assert.True(player.Policy.PlayLand());
            Assert.Equal(8, Assert.Single(player.Board, p => p.Land).Id);
            Assert.Empty(player.Graveyard);
            Assert.False(player.Policy.PlayLand());
        }, rules);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tablet_SpellUsesManaAndDoesNotGrantASecondCastAfterResolution(bool stack)
    {
        var spell = Spell("Recoverable insight", 2) with
        {
            Types = CardType.Sorcery,
            Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 1)],
        };
        Run(stack, Read(Tablet, "Artifact", TabletText), spell, (game, player) =>
        {
            Assert.True(player.Cast(1, free: true));
            Assert.Equal(8, Assert.Single(player.Graveyard));
            player.RemoveFromBoard(Assert.Single(player.Board));
            int before = player.Hand.Count;
            Assert.NotEqual(GoldfishCastResult.Progress, player.Policy.CastNext());
            player.Mana.Float(new Mana(ManaColor.Blue, 4));
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Equal(2, player.Mana.Available);
            Assert.Equal(before + 1, player.Hand.Count);
            Assert.Equal(8, Assert.Single(player.Graveyard));
            Assert.NotEqual(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Equal(2, player.Mana.Available);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Tablet_PermissionEndsOnZoneChangeOrTurnEnd(bool stack, bool leaves)
    {
        Run(stack, Read(Tablet, "Artifact", TabletText), Land, (game, player) =>
        {
            Assert.True(player.Cast(1, free: true));
            Assert.Equal(8, Assert.Single(player.Graveyard));
            if (leaves)
            {
                Assert.True(player.TakeFromGraveyard(8));
                player.RecordGraveyardCard(8);
            }
            else
            {
                player.EndTurnState();
                player.BeginTurnState();
                player.StartOwnTurn();
            }
            Assert.False(player.Policy.PlayLand());
            Assert.Equal(8, Assert.Single(player.Graveyard));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tablet_LandPermissionDoesNotSpendASecondLandDrop(bool stack)
    {
        var tablet = Read(Tablet, "Artifact", TabletText) with { CastingCost = new Cost(), ManaValue = 0 };
        Run(stack, tablet, Blank, (game, player) =>
        {
            player.PlayOwnTurn();
            Assert.Single(player.Board, p => p.Land);
            Assert.Equal(9, Assert.Single(player.Graveyard));
        }, second: Land, ninth: Land);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tablet_DisabledOrStaleInstruction_DoesNotMoveTheLibrary(bool disabled)
    {
        var rules = disabled ? Disable(Tablet) : GoldfishCardRules.Default;
        var text = disabled ? TabletText : TabletText.Replace("this turn", "until your next turn");
        Run(false, Read(Tablet, "Artifact", text, rules), Land, (game, player) =>
        {
            int top = player.TopCard;
            Assert.True(player.Cast(1, free: true));
            Assert.Equal(top, player.TopCard);
            Assert.Empty(player.Graveyard);
            Assert.Empty(player.PlayableExile);
        }, rules);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Lurrus_OneAffordablePermanentWithinLimitPerSourceWithoutLand(bool stack, bool local)
    {
        var rules = local ? LurrusRules() : GoldfishCardRules.Default;
        int limit = local ? 1 : 2;
        var card = Read(local ? "Library keeper" : Lurrus, "Creature", local ? LurrusLine.Replace("2 or less", "1 or less") : LurrusText, rules);
        Run(stack, card, Blank, (game, player) =>
        {
            Assert.True(player.Cast(1, free: true));
            foreach (int id in new[] { 2, 3, 4, 5, 6 })
            {
                Assert.True(player.Hand.Remove(id));
                player.RecordGraveyardCard(id);
            }
            player.Mana.Float(new Mana(ManaColor.Red, 8));
            player.ActivateCardModels();
            player.ActivateCardModels();
            Assert.Equal(2, player.SpellsCastThisTurn);
            Assert.Equal(8 - limit, player.Mana.Available);
            Assert.Equal(4, player.Graveyard.Count);
            Assert.Contains(2, player.Graveyard);
            Assert.Contains(3, player.Graveyard);
            Assert.Contains(4, player.Graveyard);
            Assert.Single(player.Board, p => p.Id is 5 or 6);
            Assert.DoesNotContain(player.Board, p => p.Land);
        }, rules, second: Bear(limit + 1), third: Land, fourth: Spell("Uncastable sorcery", 0) with { Types = CardType.Sorcery },
            fifth: Bear(limit), sixth: Bear(limit));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Lurrus_NoManaOrMissingSource_DoesNotMoveTheSpell(bool stack)
    {
        Run(stack, Read(Lurrus, "Creature", LurrusText), Blank, (game, player) =>
        {
            Assert.True(player.Cast(1, free: true));
            Assert.True(player.Hand.Remove(2));
            player.RecordGraveyardCard(2);
            var source = Assert.Single(player.Board);
            player.ActivateCardModels();
            Assert.Equal(-1, source.LastGraveyardCastTurn);
            player.RemoveFromBoard(source);
            player.Mana.Float(new Mana(ManaColor.Green, 2));
            player.ActivateCardModels();
            Assert.Equal(2, Assert.Single(player.Graveyard));
            Assert.Equal(2, player.Mana.Available);
        }, second: Bear(2));
    }

    [Fact]
    public void Lurrus_DisabledAndSparseCards_KeepNoNamedFallback()
    {
        var rules = Disable(Lurrus);
        foreach (var card in new[] { Read(Lurrus, "Creature", LurrusText, rules), Bear(2) with { Name = Lurrus } })
        {
            Assert.DoesNotContain(card.Effects, e => e.Kind == EffectKind.CastFromGraveyard);
            Run(false, card, Blank, (game, player) =>
            {
                Assert.True(player.Cast(1, free: true));
                Assert.True(player.Hand.Remove(2));
                player.RecordGraveyardCard(2);
                player.ActivateCardModels();
                Assert.DoesNotContain(player.Board, p => p.Id == 2);
            }, rules, second: Bear(0));
        }
    }

    [Fact]
    public void Tablet_EntryTriggerUsesLibraryAtResolutionEvenAfterSourceLeaves()
    {
        GoldfishStackPilot? pilot = null;
        TableGame game = null!;
        bool responded = false;
        pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                var owner = game.Seats[0].Player;
                if (responded || pilot!.Depth != 1 || owner.Board.Count == 0)
                {
                    return;
                }
                responded = true;
                Assert.Equal(8, owner.TopCard);
                Assert.Empty(owner.Graveyard);
                owner.RemoveFromBoard(Assert.Single(owner.Board));
                owner.Draw(1);
            },
        };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Read(Tablet, "Artifact", TabletText), .. Enumerable.Repeat(Blank, 7), Land]);
        game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                Assert.True(active.Player.Cast(1, free: true));
                Assert.True(responded);
                Assert.Contains(8, active.Player.Hand);
                Assert.Equal(9, Assert.Single(active.Player.Graveyard));
                Assert.True(active.Player.Policy.PlayLand());
                Assert.Equal(9, Assert.Single(active.Player.Board).Id);
            }
        });
        Assert.True(responded);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Lurrus_OpponentsTurnCannotUsePermission_NextOwnTurnCan(bool stack)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Read(Lurrus, "Creature", LurrusText), Bear(0), Bear(0)]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        bool repeated = false;
        game.Run(default, active =>
        {
            var player = game.Seats[0].Player;
            if (game.Turn == 1)
            {
                Assert.True(player.Cast(1, free: true));
                foreach (int id in new[] { 2, 3 })
                {
                    Assert.True(player.Hand.Remove(id));
                    player.RecordGraveyardCard(id);
                }
                player.ActivateCardModels();
                Assert.Single(player.Graveyard);
            }
            else if (game.Turn == 2)
            {
                player.ActivateCardModels();
                Assert.Single(player.Graveyard);
            }
            else if (game.Turn == 5)
            {
                player.ActivateCardModels();
                Assert.Empty(player.Graveyard);
                Assert.Equal(3, player.Board.Count);
                repeated = true;
            }
        });
        Assert.True(repeated);
    }

    [Fact]
    public void Lurrus_CounteredCast_ConsumesPermissionAndLeavesTheSpellInGraveyard()
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Read(Lurrus, "Creature", LurrusText), Bear(1)]);
        decks[1] = Deck([Blank], [TableAnswerTestDecks.Interaction("Counter target spell.")]);
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 1)) { UseCardModels = true };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool observed = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                var player = active.Player;
                Assert.True(player.Hand.Remove(1));
                player.Resolve(1);
                Assert.True(player.Hand.Remove(2));
                player.RecordGraveyardCard(2);
                player.Mana.Float(new Mana(ManaColor.White, 2));
                game.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
                player.ActivateCardModels();
                player.ActivateCardModels();
                Assert.Equal(1, player.SpellsCastThisTurn);
                Assert.Equal(2, Assert.Single(player.Graveyard));
                Assert.Equal(1, player.Mana.Available);
                Assert.Equal(game.Turn, Assert.Single(player.Board).LastGraveyardCastTurn);
                observed = true;
            }
        });
        Assert.True(observed);
    }

    [Fact]
    public void Read_InconsistentGraveyardPermissions_AreRejected()
    {
        Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Survey stone","note":"Invalid count.","rules":[
              {"line":"{{TabletLine}}","when":"enters","do":[{"action":"mill","count":2,"permission":"playThisTurn"}]}
            ]}
            """));
        Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Library keeper","note":"Wrong cap.","abilities":[
              {"line":"{{LurrusLine}}","requires":"creature","when":"yourTurn",
              "kind":"castFromGraveyard","spell":"permanent","maximumManaValue":3,"limit":1}
            ]}
            """));
        Assert.Throws<InvalidDataException>(() => LocalRules("""
            {"card":"Survey stone","note":"Incomplete permission.","rules":[
              {"line":"When this artifact enters, mill a card.","when":"enters","do":[{"action":"mill","count":1,"permission":"playThisTurn"}]}
            ]}
            """));
        Assert.Throws<InvalidDataException>(() => Read("Survey stone", "Creature", TabletLine, TabletRules()));
    }

    private static GoldfishCardRules Disable(string name) =>
        LocalRules($$"""{"card":"{{name}}","enabled":false}""");

    private static GoldfishCardRules TabletRules() => LocalRules($$"""
        {"card":"Survey stone","note":"Play a milled card.","rules":[
          {"line":"{{TabletLine}}","when":"enters","do":[{"action":"mill","count":1,"permission":"playThisTurn"}]}
        ]}
        """);

    private static GoldfishCardRules LurrusRules() => LocalRules($$"""
        {"card":"Library keeper","note":"Replay a small permanent.","abilities":[
          {"line":"{{LurrusLine.Replace("2 or less", "1 or less")}}","requires":"creature","when":"yourTurn",
          "kind":"castFromGraveyard","spell":"permanent","maximumManaValue":1,"limit":1}
        ]}
        """);

    private static GoldfishCard Read(string name, string type, string text, GoldfishCardRules? rules = null)
    {
        var source = Card(name, type, text, "{2}", 2) with { Power = "3", Toughness = "3" };
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    private static void Run(bool stack, GoldfishCard card, GoldfishCard eighth, Action<TableGame, GoldfishPlayer> act,
        GoldfishCardRules? rules = null, GoldfishCard? second = null, GoldfishCard? third = null, GoldfishCard? fourth = null,
        GoldfishCard? fifth = null, GoldfishCard? sixth = null, GoldfishCard? ninth = null, GoldfishCard? tenth = null,
        GoldfishCard? eleventh = null)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [card, second ?? Blank, third ?? Blank, fourth ?? Blank, fifth ?? Blank, sixth ?? Blank,
            Blank, eighth, ninth ?? Blank, tenth ?? Blank, eleventh ?? Blank]) with
        { CardRules = rules ?? GoldfishCardRules.Default };
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                ran = true;
                act(game, active.Player);
                Assert.Null(pilot?.StopReason);
            }
        });
        Assert.True(ran);
    }
}
