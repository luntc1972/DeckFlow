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
    public void CastNext_PaysForExactNormalOrOverloadedBounce(int mana, bool blueMana, bool cast, bool overload)
    {
        GoldfishCard rift = Rift();
        var decks = TableTestDecks.Create();
        decks[2] = Deck([Blank], [rift, Body("Own creature", 1, 1), .. Enumerable.Repeat(blueMana ? Island : Land, mana)]);
        decks[0] = Deck([Body("Opposing commander", 6, 2)], [Body("Opposing creature", 3, 2), Island]);
        decks[3] = Deck([Blank], [Body("Other opponent creature", 1, 1)]);
        TableGame game = Game(decks);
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
    [Fact]
    public void CastNext_OverloadedRiftCanBeCounteredAtItsPrintedManaValue()
    {
        var decks = TableTestDecks.Create();
        decks[2] = Deck([Blank], [Rift(), .. Enumerable.Repeat(Island, 7)]);
        decks[0] = Deck([Body("Shielded commander", 2, 2)], [Interaction("Counter target spell with mana value 2 or less."), Island]);
        TableGame game = Game(decks);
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
            Assert.True(counterMana.Tapped);
            Assert.Empty(defender.Player.Hand);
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
