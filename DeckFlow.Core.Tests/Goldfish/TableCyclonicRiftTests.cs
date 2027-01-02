using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies Cyclonic Rift's supported normal and overloaded casting and resolution rules.</summary>
public sealed class TableCyclonicRiftTests
{
    private const string RiftOracle = "Return target nonland permanent you don't control to its owner's hand."
        + "\nOverload {6}{U} (You may cast this spell for its overload cost. If you do, change \"target\" in its text to \"each.\")";

    /// <summary>Checks that the pilot pays the selected Rift cost and returns the appropriate permanents.</summary>
    [Theory]
    [InlineData(1, true, false, false)]
    [InlineData(2, true, true, false)]
    [InlineData(6, true, true, false)]
    [InlineData(7, true, true, true)]
    [InlineData(7, false, false, false)]
    [InlineData(2, true, true, false, true)]
    [InlineData(6, true, true, false, true)]
    [InlineData(7, true, true, true, true)]
    public void CastNext_PaysForExactNormalOrOverloadedBounce(int mana, bool blueMana, bool cast, bool overload, bool stack = false)
    {
        GoldfishCard rift = Rift();
        var decks = TableTestDecks.Create();
        decks[2] = Deck([Blank], [rift, Body("Own creature", 1, 1), .. Enumerable.Repeat(blueMana ? Island : Land, mana)]);
        decks[0] = Deck([Body("Opposing commander", 6, 2)], [Body("Opposing creature", 3, 2), Island]);
        decks[3] = Deck([Blank], [Body("Other opponent creature", 1, 1)]);
        TableGame game = stack
            ? new(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true },
                stackPilot: new GoldfishStackPilot { UseCardModels = true })
            : Game(decks);
        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            TableGame.Seat opponent = game.Seats[0];
            TableGame.Seat other = game.Seats[3];
            Permanent commander = Place(opponent, 0);
            Permanent creature = Place(opponent, 1);
            Permanent otherCreature = Place(other, 1);
            Permanent token = TableTestDecks.AddCreature(other, Body("Token", 1, 0));
            Permanent own = Place(caster, 2);
            Assert.False(rift.TableInteraction.Matches(caster, own, caster));
            opponent.Player.EnterLand(2, forceTapped: false);
            Permanent enemyLand = opponent.Player.Board[^1];
            opponent.Player.Hand.Clear();
            other.Player.Hand.Clear();
            caster.Player.Hand.Clear();
            caster.Player.Hand.Add(1);
            for (int id = 3; id < 3 + mana; id++)
            {
                caster.Player.EnterLand(id, forceTapped: false);
            }

            Assert.Equal(cast ? GoldfishCastResult.Progress : GoldfishCastResult.None, caster.Player.Policy.CastNext());

            Assert.Equal(cast, commander.Removed);
            Assert.Equal(overload, creature.Removed);
            Assert.Equal(overload, otherCreature.Removed);
            Assert.Equal(overload, token.Removed);
            Assert.DoesNotContain(0, opponent.Player.Hand);
            Assert.Equal(overload, opponent.Player.Hand.Contains(1));
            Assert.Equal(overload, other.Player.Hand.Contains(1));
            Assert.DoesNotContain(-1, other.Player.Hand);
            Assert.False(own.Removed);
            Assert.False(enemyLand.Removed);
            Assert.Equal(cast ? overload ? 7 : 2 : 0, caster.Player.Board.Count(source => source.Land && source.Tapped));
            Assert.Equal(overload ? 1 : 0, caster.SweepersCast);
        });
    }

    /// <summary>Checks that overloaded Rift returns opposing nonland permanents even when they have hexproof.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(7, true)]
    public void CastNext_OverloadDoesNotTargetThroughHexproof(int mana, bool bounced)
    {
        var decks = TableTestDecks.Create();
        decks[2] = Deck([Blank], [Rift(), .. Enumerable.Repeat(Island, mana)]);
        decks[0] = Deck([Body("Shielded commander", 2, 2)], []);
        TableGame game = Game(decks);
        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            TableGame.Seat opponent = game.Seats[0];
            Permanent target = Place(opponent, 0);
            TableProtection.Grant(opponent.Player);
            caster.Player.Hand.Clear();
            caster.Player.Hand.Add(1);
            for (int id = 2; id < 2 + mana; id++)
            {
                caster.Player.EnterLand(id, forceTapped: false);
            }

            Assert.Equal(bounced ? GoldfishCastResult.Progress : GoldfishCastResult.None, caster.Player.Policy.CastNext());

            Assert.Equal(bounced, target.Removed);
        });
    }

    /// <summary>Checks that a free Rift leaves mana available and uses its ordinary single target.</summary>
    [Fact]
    public void Cast_FreeRiftUsesOnlyItsNormalTargetWithoutSpendingMana()
    {
        var decks = TableTestDecks.Create();
        decks[2] = Deck([Blank], [Rift(), .. Enumerable.Repeat(Island, 7)]);
        decks[0] = Deck([Body("Commander", 3, 2)], [Body("Other creature", 2, 2)]);
        TableGame game = Game(decks);
        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Permanent commander = Place(game.Seats[0], 0);
            Permanent other = Place(game.Seats[0], 1);
            caster.Player.Hand.Clear();
            caster.Player.Hand.Add(1);
            for (int id = 2; id < 9; id++)
            {
                caster.Player.EnterLand(id, forceTapped: false);
            }

            Assert.True(caster.Player.Cast(1, free: true));

            Assert.True(commander.Removed);
            Assert.False(other.Removed);
            Assert.Equal(0, caster.SweepersCast);
            Assert.All(caster.Player.Board, source => Assert.False(source.Tapped));
        });
    }

    /// <summary>Verifies that overload changes the payment while the counterspell uses Rift's printed mana value.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_OverloadedRiftCanBeCounteredAtItsPrintedManaValue(bool stack)
    {
        var decks = TableTestDecks.Create();
        decks[2] = Deck([Blank], [Rift(), .. Enumerable.Repeat(Island, 7)]);
        decks[0] = Deck([Body("Shielded commander", 2, 2)], [Interaction("Counter target spell with mana value 2 or less."), Island]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        pilot?.UseTablePolicy();
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true }, stackPilot: pilot);
        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            TableGame.Seat defender = game.Seats[0];
            Permanent target = Place(defender, 0);
            TableProtection.Grant(defender.Player);
            Permanent counterMana = Prepare(defender, hand: 1, land: 2);
            caster.Player.Hand.Clear();
            caster.Player.Hand.Add(1);
            for (int id = 2; id < 9; id++)
            {
                caster.Player.EnterLand(id, forceTapped: false);
            }

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());

            Assert.False(target.Removed);
            Assert.Equal(0, caster.SweepersCast);
            Assert.Equal(1, caster.SpellsCountered);
            Assert.Equal(1, defender.CounterspellsUsed);
            // Overload threatens the board without targeting a specific core permanent.
            Assert.Equal(0, defender.CoreRemovalCounterspellsUsed);
            Assert.True(counterMana.Tapped);
            Assert.Empty(defender.Player.Hand);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_OverloadDoesNotInviteSelfCounterOrDefendAnotherSeatsCommander(bool noncore)
    {
        var counter = Interaction("Counter target spell with mana value 2 or less.");
        var decks = TableTestDecks.Create();
        decks[2] = Deck([Body("Own commander", 2, 2)], [Rift(), counter, .. Enumerable.Repeat(Island, 8)]);
        decks[0] = Deck([Blank], [counter, Island, Body("Ordinary creature", 1, 1)]);
        decks[3] = Deck([Body("Other commander", 2, 2)], []);
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        pilot.UseTablePolicy();
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true }, stackPilot: pilot);
        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var observer = game.Seats[0];
            var mana = Prepare(observer, hand: 1, land: 2);
            if (noncore)
            {
                Place(observer, 3);
            }
            var defender = game.Seats[3];
            var commander = Place(defender, 0);
            TableProtection.Grant(defender.Player);
            Place(caster, 0);
            caster.Player.Hand.Clear();
            caster.Player.Hand.AddRange([1, 2]);
            for (int id = 3; id <= 10; id++)
            {
                caster.Player.EnterLand(id);
            }

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());

            Assert.True(commander.Removed);
            Assert.Equal(1, caster.SweepersCast);
            Assert.Equal(0, caster.CounterspellsUsed);
            Assert.Contains(2, caster.Player.Hand);
            Assert.Equal(0, observer.CounterspellsUsed);
            Assert.Contains(1, observer.Player.Hand);
            Assert.False(mana.Tapped);
        });
    }

    /// <summary>Checks that only the exact printed Rift receives the supported table profile and solo cannot invent a target.</summary>
    [Fact]
    public void Profile_ExactRiftDoesNotEnableOtherBounceAndSoloStillHasNoTarget()
    {
        GoldfishCard other = Interaction("Return target nonland permanent you don't control to its owner's hand.");
        Assert.False(other.TableInteraction.IsSupported);
        GoldfishCard rift = Rift();
        var game = new GoldfishGame(Deck([Blank], [rift, Island]), null, 7, 0, null,
            new GoldfishScript { KeepOpeningHand = true });
        Assert.False(game.Player.Driver.CanPlay(rift));
    }

    [Fact]
    public void Profile_OverloadReminder_AcceptsTypographyButRejectsQuotedRiders()
    {
        var printed = Read("Alternate", RiftOracle.Replace('\'', '’'));
        Assert.NotNull(printed.TableInteraction.OverloadCost);
        Assert.All(printed.Lines, line => Assert.False(line.NeedsReading));
        Assert.Null(Read("Alternate", RiftOracle + " \"Draw a card.\"").TableInteraction.OverloadCost);
        Assert.Null(Read("Alternate", RiftOracle.Split(" (")[0] + " (Unsupported.)").TableInteraction.OverloadCost);
    }

    private const string Modes = "Choose one —\n• Destroy target artifact.\n"
        + "• Change the target of target spell or ability with a single target.\n"
        + "• One or two target creatures can't block this turn.";

    [Theory]
    [InlineData("Untimely Malfunction", Modes, false)]
    [InlineData("Alternate modes", Modes, false)]
    [InlineData("Cyclonic Rift", RiftOracle, true)]
    [InlineData("Alternate overload", RiftOracle, true)]
    public void Profile_MultipleInstructions_RequiresCompleteEnabledTemplate(string name, string text, bool bounce)
    {
        var disabled = GoldfishMerchantTests.LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        var spell = Read(name, text);
        Assert.NotNull(spell.TypedTarget);
        Assert.Equal(bounce, spell.TableInteraction.OverloadCost is not null);
        Assert.Equal(bounce ? TableRemoval.Victims.Nonland : TableRemoval.Victims.Artifact, spell.TableInteraction.Types);
        Assert.False(Read(name, text, disabled).TableInteraction.IsSupported);
        Assert.False(Read(name, text + "\nDraw a card.").TableInteraction.IsSupported);
        if (bounce)
        {
            Assert.All(spell.Lines, line => Assert.False(line.NeedsReading));
            Assert.NotNull(Read(name, text.Split(" (")[0]).TableInteraction.OverloadCost);
        }
        else
        {
            Assert.Contains(spell.Lines, line => line.Text.Contains("Destroy target artifact") && !line.NeedsReading);
            Assert.Contains(spell.Lines, line => line.Text.Contains("can't block") && line.NeedsReading);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_ArtifactMode_RemovesOnlyTheChosenArtifact(bool stack)
    {
        var spell = Read("Alternate modes", Modes);
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [spell]);
        decks[1] = Deck([Blank], [Blank with { IsPermanent = true, Types = GoldfishCard.CardType.Artifact },
            TableTestDecks.Creature("Visitor", 2)]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                ran = true;
                var opponent = game.Seats[1];
                var artifact = Place(opponent, 1);
                var creature = Place(opponent, 2);
                Assert.False(spell.TableInteraction.Matches(opponent, creature, active));
                var target = new TableRemoval.Target(opponent, artifact, spell.TableInteraction, active);
                Assert.True(active.Player.Cast(1, free: true, target: target));
                Assert.True(artifact.Removed);
                Assert.False(creature.Removed);
            }
        });
        Assert.True(ran);
    }

    private static GoldfishCard Read(string name, string line, GoldfishCardRules? rules = null)
    {
        var source = Card(name, "Instant", line, "{1}{R}", 2);
        var (_, cards) = GoldfishCardProfiler.ProfileCards([
            new DeckFlow.Core.Manabase.DeckCardEntry { Card = source, Quantity = 1 },
        ], rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    /// <summary>Builds a card profile from Cyclonic Rift's printed target and overload wording.</summary>
    private static GoldfishCard Rift() =>
        Assert.Single(Profile(Card("Cyclonic Rift", "Instant", RiftOracle, "{1}{U}", 2)).Library, card => card.Name == "Cyclonic Rift");

    /// <summary>Places a fixture permanent on a player's battlefield for the bounce test.</summary>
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
