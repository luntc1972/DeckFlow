using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Tracks spells cast before this spell, distinct from copies placed on the stack.</summary>
public sealed class GoldfishStormTests
{
    private const string Drain = "Target player loses 2 life and you gain 2 life.\nStorm";
    private const string Reminder = " (When you cast this spell, copy it for each spell cast before it this turn. You may choose new targets for the copies.)";
    private const string Tendrils = "Tendrils of Agony";
    private const string Alias = """
        {
          "card": "Night Tide",
          "note": "Copy the targeted life change.",
          "storm": {
            "line": "Storm",
            "chooseNewTargets": true,
            "effect": "targetPlayerLosesLife",
            "effectLine": "Target player loses 3 life and you gain 1 life.",
            "count": 3,
            "gain": 1
          }
        }
        """;

    private static GoldfishCard Read(string name, string text, GoldfishCardRules? rules = null)
    {
        var source = Card(name, "Sorcery", text, "{2}{B}{B}", 4);
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_AnotherNameAndAmounts_CountsPriorCastsByEliminatedPlayers(bool stack)
    {
        var rules = LocalRules(Alias);
        var spell = Read("Night Tide", "Target player loses 3 life and you gain 1 life.\nStorm", rules);
        Assert.Equal(GoldfishCardStatus.Full, spell.ReadingStatus);
        Run(spell, stack, (game, active) =>
        {
            var departed = game.Seats[2];
            departed.Player.TakeFromOrigin(1);
            departed.Player.Driver.ChangeLife(-40, checkForLoss: true);
            game.StackPilot?.FinishModelAction();
            Assert.NotNull(departed.Loss);
            game.Seats[3].Player.TakeFromOrigin(1);
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(43, active.Life);
            Assert.Equal(71, game.Seats[1].Life + game.Seats[3].Life);
            Assert.Equal(1, active.Player.SpellsCastThisTurn);
        }, rules: rules);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_ProliferateOncePerCopy_FollowingStormCountsOnlyRealCasts(bool stack)
    {
        var spell = Read("Radstorm", "Storm\nProliferate.");
        Run(spell, stack, (game, active) =>
        {
            var rival = game.Seats[2];
            rival.Player.TakeFromOrigin(1);
            rival.Poison = 1;
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(3, rival.Poison);
            Assert.True(active.Player.Cast(2, free: true));
            Assert.Equal(6, rival.Poison);
            Assert.Equal(2, active.Player.SpellsCastThisTurn);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_OneTriggerCopiesCanSplitLethal_AvoidsProtectedPlayers(bool stack)
    {
        Run(Read(Tendrils, Drain + Reminder), stack, (game, active) =>
        {
            game.Seats[1].Life = 2;
            game.Seats[2].Life = 4;
            game.Seats[3].ProtectedUntilUntap = true;
            game.Seats[2].Player.TakeFromOrigin(1);
            game.Seats[3].Player.TakeFromOrigin(1);
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(46, active.Life);
            Assert.NotNull(game.Seats[1].Loss);
            Assert.NotNull(game.Seats[2].Loss);
            Assert.Equal(40, game.Seats[3].Life);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_DelayedCopyPlusStorm_TriggersMagecraftForEachWithoutRecursiveStorm(bool stack)
    {
        var next = Read("Galvanic Iteration",
            "When you next cast an instant or sorcery spell this turn, copy that spell. You may choose new targets for the copy.");
        var artist = Card("Storm-Kiln Artist", "Creature — Dwarf Shaman",
            "This creature gets +1/+0 for each artifact you control.\n"
            + "Magecraft — Whenever you cast or copy an instant or sorcery spell, create a Treasure token.", "{3}{R}", 4);
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = artist, Quantity = 1 }],
            GoldfishCardRules.Default);
        var watcher = Assert.Single(cards);
        Run(Read(Tendrils, Drain), stack, (game, active) =>
        {
            var player = active.Player;
            player.Board.Add(new GoldfishPlayer.Permanent(watcher, -1, 0, false, false, 2));
            Assert.True(player.Cast(2, free: true));
            Assert.True(player.Cast(1, free: true));
            Assert.Equal(46, active.Life);
            Assert.Equal(114, game.Seats.Skip(1).Sum(s => s.Life));
            Assert.Equal(2, player.SpellsCastThisTurn);
            Assert.Equal(4, player.TokenCount(GoldfishTokenType.Treasure));
        }, partner: next);
    }

    [Fact]
    public void Cast_CounterOriginal_CopiesSurviveAndAnswerDoesNotIncreaseCount()
    {
        Run(Read(Tendrils, Drain), true, (game, active) =>
        {
            game.Seats[2].Player.TakeFromOrigin(1);
            game.Seats[3].Player.TakeFromOrigin(1);
            game.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            Assert.False(active.Player.Cast(1, free: true));
            Assert.Equal(44, active.Life);
            Assert.Equal(116, game.Seats.Skip(1).Sum(s => s.Life));
            Assert.Equal(1, active.Player.SpellsCastThisTurn);
        }, counter: true);
    }

    [Fact]
    public void Cast_HexproofResolvedAfterCopiesPlaced_AllIllegalTargetsGiveNoLife()
    {
        TableGame.Seat? target = null;
        bool responded = false;
        Run(Read(Tendrils, Drain), true, (game, active) =>
        {
            target = game.Seats[1];
            game.Seats[2].ProtectedUntilUntap = true;
            game.Seats[3].ProtectedUntilUntap = true;
            game.Seats[2].Player.TakeFromOrigin(1);
            game.Seats[3].Player.TakeFromOrigin(1);
            Assert.False(active.Player.Cast(1, free: true));
            Assert.True(responded);
            Assert.Equal(40, target.Life);
            Assert.Equal(40, active.Life);
        }, priority: depth =>
        {
            if (depth == 3 && target is not null)
            {
                var shield = Interaction("You have hexproof.", "Enchantment");
                target.Player.Board.Add(new GoldfishPlayer.Permanent(shield, -1, 0, false, false, 0));
                responded = true;
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_DisabledStorm_OrdinaryProliferateStillResolvesOnce(bool stack)
    {
        var rules = LocalRules("""{"card":"Radstorm","enabled":false}""");
        Run(Read("Radstorm", "Storm\nProliferate.", rules), stack, (game, active) =>
        {
            var rival = game.Seats[2];
            rival.Player.TakeFromOrigin(1);
            rival.Poison = 1;
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(2, rival.Poison);
        }, rules: rules);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cast_DisabledOrStale_NoNameBasedLifeChange(bool disabled)
    {
        var rules = disabled ? LocalRules("""{"card":"Tendrils of Agony","enabled":false}""") : GoldfishCardRules.Default;
        var spell = Read(Tendrils, disabled ? Drain : Drain + " only during combat.", rules);
        Assert.NotEqual(GoldfishCardStatus.Full, spell.ReadingStatus);
        Run(spell, true, (game, active) =>
        {
            game.Seats[2].Player.TakeFromOrigin(1);
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(40, active.Life);
            Assert.Equal(120, game.Seats.Skip(1).Sum(s => s.Life));
        }, rules: rules);
    }

    [Fact]
    public void Profile_StaleLocalStorm_RejectsDifferentEffectAndReminderRider()
    {
        var rules = LocalRules(Alias);
        Assert.Throws<InvalidDataException>(() => Read("Night Tide", Drain, rules));
        Assert.Throws<InvalidDataException>(() => Read("Night Tide",
            "Target player loses 3 life and you gain 1 life.\nStorm" + Reminder + " Draw a card.", rules));
        Assert.Throws<InvalidDataException>(() => LocalRules(Alias.Replace("\"count\": 3", "\"count\": 4")));
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    public void TryWin_InterruptedSoloCombo_KeepsTargetsForSurvivingSpellAndCopies(bool countered, int drain)
    {
        var spell = Read(Tendrils, Drain) with { CastingCost = new Cost() };
        var piece = TableTestDecks.Creature("Engine", 1) with { CastingCost = new Cost() };
        var combo = new GoldfishCombo([spell.Name, piece.Name], GoldfishComboResult.Win);
        var deck = Deck([Blank], [spell, piece, Spell("Setup", 0)], combo);
        var stats = new GoldfishStatistics();
        var game = new GoldfishGame(deck, PodProfile.ForBracket(3), 1, 0, stats, new GoldfishScript
        {
            KeepOpeningHand = true,
            KeepDeckOrder = true,
            RivalRoll = _ => 0,
            RivalAnswers = [[countered ? GoldfishRival.Answer.Counterspell : GoldfishRival.Answer.Removal], [], []],
        });
        typeof(GoldfishGame).GetProperty(nameof(GoldfishGame.Turn),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(game, 1);
        var player = game.Player!;
        player.Open();
        player.TakeFromOrigin(3);
        var attempts = GoldfishCombos.BuildAttempts(deck.Library, [combo]);
        double before = game.Rivals.Sum(rival => rival.Life);
        double own = game.Life;
        Assert.True(new GoldfishCombos(player, attempts).TryWin());
        Assert.Equal(1, stats.Stopped);
        Assert.Equal(before - drain, game.Rivals.Sum(rival => rival.Life));
        Assert.Equal(own + drain, game.Life);
        Assert.Contains(1, player.Graveyard);
        if (!countered)
        {
            Assert.Contains(2, player.Graveyard);
        }
    }

    [Fact]
    public void ResolveComboPieces_TargetDiesBeforeOriginal_NoComboWinOrRetarget()
    {
        var first = Spell("Everyone loses two", 0) with
        {
            Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 2)],
        };
        var game = new GoldfishGame(Deck([Blank], [first, Read(Tendrils, Drain)]), null, 1, 0, null,
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var player = game.Player!;
        player.Open();
        game.Rivals[0].Life = 2;
        double life = game.Life;
        bool won = player.Driver.ResolveComboPieces([1, 2], null, []);

        Assert.False(game.Rivals[0].Alive);
        Assert.False(game.Finished);
        Assert.False(won);
        Assert.Equal(life + 2, game.Life);
        Assert.Contains(2, player.Graveyard);
    }

    [Fact]
    public void MayCast_EveryOpponentProtected_DoesNotChooseSelfForDrain()
    {
        Run(Read(Tendrils, Drain), true, (game, active) =>
        {
            foreach (var opponent in game.Seats.Skip(1))
            {
                opponent.ProtectedUntilUntap = true;
            }
            Assert.False(active.Player.MayCast(1));
        });
    }

    private static void Run(GoldfishCard spell, bool stack, Action<TableGame, TableGame.Seat> act,
        GoldfishCardRules? rules = null, bool counter = false, Action<int>? priority = null, GoldfishCard? partner = null)
    {
        var deck = Deck([Blank], [spell, partner ?? spell]) with { CardRules = rules ?? GoldfishCardRules.Default };
        var defender = Deck([Blank], [counter ? Interaction("Counter target spell.") : Blank]);
        StackAnswer[] answers = counter ? [new StackAnswer(1, 1, 1)] : [];
        GoldfishStackPilot? pilot = null;
        pilot = stack ? new GoldfishStackPilot(answers)
        {
            UseCardModels = true,
            BeforePriority = _ => priority?.Invoke(pilot!.Depth),
        } : null;
        var game = new TableGame([deck, defender, Deck([Blank], [Blank]), Deck([Blank], [Blank])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                ran = true;
                act(game, active);
            }
        });
        Assert.True(ran);
    }
}
