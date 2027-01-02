using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishFlashbackCopyTests
{
    private const string Name = "Galvanic Iteration";
    private const string Copy = "When you next cast an instant or sorcery spell this turn, copy that spell. You may choose new targets for the copy.";
    private const string Printed = Copy + "\nFlashback {1}{U}{R} (You may cast this card from your graveyard for its flashback cost. Then exile it.)";
    private const string Alias = "Second Echo";

    [Fact]
    public void Profile_ExactInstructions_RequireThePrintedFlashbackLine()
    {
        var card = Read();
        Assert.Single(card.Rules);
        Assert.NotNull(card.FlashbackCost);
        Assert.All(card.Lines, line => Assert.False(line.NeedsReading));

        // A sparse, copy-only fixture has no permission to leave the graveyard.
        var sparse = Read(Copy);
        Assert.Single(sparse.Rules);
        Assert.Null(sparse.FlashbackCost);
        var disabled = Read(rules: LocalRules("""{"card":"Galvanic Iteration","enabled":false}"""));
        Assert.Empty(disabled.Rules);
        Assert.Null(disabled.FlashbackCost);
        Assert.Throws<InvalidDataException>(() => LocalRules(Template("{1}{R}", Name)));
    }

    [Theory]
    [InlineData(Copy + "\nFlashback {2}{U}{R}")]
    [InlineData(Copy + "\nFlashback {1}{U}{R} (Draw a card.)")]
    [InlineData(Copy + "\nFlashback {1}{U}{R}\nFlashback {1}{U}{R}")]
    [InlineData(Copy + " \"Draw a card.\"\nFlashback {1}{U}{R}")]
    [InlineData("Draw a card.\nFlashback {1}{U}{R}")]
    public void Profile_StaleOrAdditionalQuotedInstruction_DoesNotGrantFlashback(string text)
    {
        var card = Read(text);
        Assert.Null(card.FlashbackCost);
        Assert.Empty(card.Rules);
    }

    [Fact]
    public void Profile_LocalCopy_ValidatesCostAndSpelling()
    {
        var rules = LocalRules(Template("{1}{B}"));
        var card = Read(Copy + "\nFlashback {1}{B}", rules, Alias);
        Assert.NotNull(card.FlashbackCost);
        Assert.Single(card.Rules);
        Assert.Throws<InvalidDataException>(() => Read(Printed, rules, Alias));
        Assert.Throws<InvalidDataException>(() => Read(Copy, rules, Alias));
        Assert.Throws<InvalidDataException>(() => LocalRules(Template("{X}{B}")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_NormalThenFlashback_PaysEachPrintedCostAndCopiesOncePerResolution(bool stack)
    {
        Run(Read(), stack, (game, player) =>
        {
            var owner = game.Seats[0];
            owner.Life = 30;
            player.Mana.Float(new Mana(ManaColor.Blue, 1));
            player.Mana.Float(new Mana(ManaColor.Red, 1));
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Equal(0, player.Mana.Available);
            Assert.Contains(1, player.Graveyard);
            Assert.DoesNotContain(1, player.Hand);
            Assert.True(player.Cast(2, free: true));
            Assert.Equal(34, owner.Life);
            Assert.Equal(2, player.SpellsCastThisTurn);

            var permission = Assert.IsType<GoldfishPlayer.GraveyardCastCost>(player.FlashbackPermission(1));
            player.Mana.Float(new Mana(ManaColor.Red, 2));
            Assert.False(player.Cast(1, graveyardCost: permission));
            Assert.Equal(2, player.Mana.Available);
            Assert.Contains(1, player.Graveyard);
            player.Mana.Float(new Mana(ManaColor.Blue, 1));
            Assert.True(player.Cast(1, graveyardCost: permission));
            Assert.Equal(0, player.Mana.Available);
            Assert.DoesNotContain(1, player.Graveyard);
            Assert.Null(player.FlashbackPermission(1));
            Assert.True(player.Cast(3, free: true));
            Assert.Equal(38, owner.Life);
            Assert.True(player.Cast(4, free: true));
            Assert.Equal(40, owner.Life);
            Assert.Equal(5, player.SpellsCastThisTurn);
            player.Mana.Float(new Mana(ManaColor.Blue, 1));
            player.Mana.Float(new Mana(ManaColor.Red, 2));
            Assert.False(player.Cast(1, graveyardCost: permission));
            Assert.Equal(3, player.Mana.Available);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_CounteredFlashback_ExilesAndNeverArmsCopy(bool stack)
    {
        // A renamed five-mana spell is a threat in the legacy table's counter policy.
        var rules = LocalRules(Template("{1}{B}"));
        var card = Read(Copy + "\nFlashback {1}{B}", rules, Alias);
        Run(card, stack, (game, player) =>
        {
            Assert.True(player.Hand.Remove(1));
            player.RecordGraveyardCard(1);
            player.Board.Add(new GoldfishPlayer.Permanent(TableAnswerTestDecks.Body("Threat", 7, 7), -1, 0, false, false, 7));
            game.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            player.Mana.Float(new Mana(ManaColor.Black, 2));
            Assert.NotNull(player.FlashbackPermission(1));
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Equal(1, game.Seats[1].CounterspellsUsed);
            Assert.Equal(0, player.Mana.Available);
            Assert.Equal(1, player.SpellsCastThisTurn);
            Assert.DoesNotContain(1, player.Hand);
            Assert.DoesNotContain(1, player.Graveyard);
            Assert.Null(player.FlashbackPermission(1));
            Assert.True(player.Cast(2, free: true));
            Assert.Equal(42, game.Seats[0].Life);
        }, rules);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void CastNext_AffordableCopyAndPayoff_CastsCopyFirst(bool stack, bool flashback)
    {
        Run(Read(), stack, (game, player) =>
        {
            player.Mana.Float(new Mana(ManaColor.Blue, 1));
            player.Mana.Float(new Mana(ManaColor.Red, flashback ? 5 : 4));
            if (flashback)
            {
                Assert.True(player.Hand.Remove(1));
                player.RecordGraveyardCard(1);
            }
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.DoesNotContain(1, player.Hand);
            Assert.Equal(!flashback, player.Graveyard.Contains(1));
            Assert.Equal(3, player.Mana.Available);
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Equal(44, game.Seats[0].Life);
            Assert.Equal(2, player.SpellsCastThisTurn);
            Assert.Equal(0, player.Mana.Available);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_WhenOnlyPayoffFits_PreservesTheProfitablePlay(bool stack)
    {
        Run(Read(), stack, (game, player) =>
        {
            player.Mana.Float(new Mana(ManaColor.Blue, 1));
            player.Mana.Float(new Mana(ManaColor.Red, 2));
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Contains(1, player.Hand);
            Assert.Equal(42, game.Seats[0].Life);
            Assert.Equal(0, player.Mana.Available);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_CopyAlreadyWaiting_UsesPayoffBeforeRecastingSetup(bool stack)
    {
        Run(Read(), stack, (game, player) =>
        {
            player.Mana.Float(new Mana(ManaColor.Blue, 2));
            player.Mana.Float(new Mana(ManaColor.Red, 6));
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Equal(44, game.Seats[0].Life);
            Assert.Contains(1, player.Graveyard);
            Assert.NotNull(player.FlashbackPermission(1));
            Assert.Equal(3, player.Mana.Available);
        });
    }

    [Fact]
    public void CastNext_RealFlashbackCounteredOnStack_ExilesWithoutCopying()
    {
        Run(Read(), true, (game, player) =>
        {
            Assert.True(player.Hand.Remove(1));
            player.RecordGraveyardCard(1);
            player.Mana.Float(new Mana(ManaColor.Blue, 1));
            player.Mana.Float(new Mana(ManaColor.Red, 2));
            game.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            var permission = Assert.IsType<GoldfishPlayer.GraveyardCastCost>(player.FlashbackPermission(1));
            Assert.False(player.Cast(1, graveyardCost: permission));
            Assert.Equal(1, game.Seats[1].CounterspellsUsed);
            Assert.DoesNotContain(1, player.Graveyard);
            Assert.DoesNotContain(1, player.Hand);
            Assert.Equal(0, player.Mana.Available);
            Assert.True(player.Cast(2, free: true));
            Assert.Equal(42, game.Seats[0].Life);
        }, scriptedCounter: true);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void CastNext_CopySetupReservesBlueForCantrip_UsesSecondMountainForGeneric(bool stack, bool flashback)
    {
        // The real flashback cost and a local card's normal cost each have a generic pip.
        var rules = flashback ? GoldfishCardRules.Default : LocalRules(Template("{1}{U}{R}"));
        var setup = flashback ? Read() : Read(Printed, rules, Alias, ("{1}{U}{R}", 3));
        var cantrip = Spell("Blue cantrip", 1) with
        {
            Types = CardType.Instant,
            CastingCost = new Cost { Symbols = [new Symbol(ManaColor.Blue)] },
            Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 1)],
        };

        Run(setup, stack, (game, player) =>
        {
            if (flashback)
            {
                Assert.True(player.Hand.Remove(1));
                player.RecordGraveyardCard(1);
            }
            foreach (var color in new[] { ManaColor.Blue, ManaColor.Red, ManaColor.Blue, ManaColor.Red })
            {
                var land = new GoldfishCard { Name = color.ToString(), IsLand = true, LandMana = new Mana(color, 1) };
                player.Board.Add(new GoldfishPlayer.Permanent(land, -1, 0, true, false, 0));
            }

            int before = player.Library.Length;
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Equal(before, player.Library.Length);
            Assert.Equal(1, player.Mana.Available);
            Assert.Contains(2, player.Hand);
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Equal(before - 2, player.Library.Length);
            Assert.Equal(2, player.SpellsCastThisTurn);
            Assert.Equal(0, player.Mana.Available);
        }, rules, payoff: cantrip);
    }

    private static string Template(string cost, string name = Alias) => $$"""
        {"card":"{{name}}","note":"Echo","rules":[{"line":"{{Copy}}","when":"spellResolution",
         "flashback":"{{cost}}","do":[{"action":"copyNextSpell"}]}]}
        """;

    private static GoldfishCard Read(string text = Printed, GoldfishCardRules? rules = null, string name = Name,
        (string Cost, int Value)? mana = null)
    {
        var (cost, value) = mana ?? (name == Name ? ("{U}{R}", 2) : ("{4}{R}", 5));
        var data = Card(name, "Instant", text, cost, value) with
        {
            Keywords = ["Flashback"],
        };
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = data, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    private static void Run(GoldfishCard source, bool stack, Action<TableGame, GoldfishPlayer> test,
        GoldfishCardRules? rules = null, bool scriptedCounter = false, GoldfishCard? payoff = null)
    {
        var decks = TableTestDecks.Create();
        var reward = Spell("Small gift", 3) with
        {
            Types = CardType.Instant,
            Effects = [new Effect(EffectKind.LifeGain, Trigger.Resolution, 2)],
        };
        decks[0] = Deck([Blank], payoff is null ? [source, reward, reward, reward] : [source, payoff]) with
        {
            CardRules = rules ?? GoldfishCardRules.Default,
        };
        decks[1] = Deck([Blank], [TableAnswerTestDecks.Interaction("Counter target spell.")]);
        var pilot = scriptedCounter ? new GoldfishStackPilot(new StackAnswer(1, 1, 1)) { UseCardModels = true }
            : stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        pilot?.UseTablePolicy();
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                ran = true;
                test(game, active.Player);
            }
        });
        Assert.True(ran);
        Assert.Null(pilot?.StopReason);
    }
}
