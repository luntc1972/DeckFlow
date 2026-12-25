using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Scripted removal targeting, timing, and sweeper accounting.</summary>
public sealed class TableRemovalTests
{
    /// <summary>Each supported type and the opponent-only qualifier are read by the table.</summary>
    [Theory]
    [InlineData("creature")]
    [InlineData("artifact")]
    [InlineData("enchantment")]
    [InlineData("planeswalker")]
    [InlineData("nonland permanent")]
    [InlineData("permanent")]
    public void ProfilesSupportedTargets(string kind)
    {
        GoldfishCard spell = Removal($"Exile target {kind} you don't control.");
        Assert.Equal(kind.Replace(" ", ""), spell.TableRemovalKind.ToString(), ignoreCase: true);
        Assert.True(spell.TableExile);
    }

    /// <summary>Illegal permanents and seats without a legal target are skipped before paying.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HitsHighestThreatLegalTarget(bool strongestSeatHasTarget)
    {
        TableGame game = WithSpell(Removal("Destroy target artifact you don't control."));
        Permanent illegal = Add(game, 0, 20);
        Permanent ownArtifact = Add(game, 2, 40, CardType.Artifact);
        Permanent nextSeatArtifact = Add(game, 3, 3, CardType.Artifact);
        Permanent? firstSeatArtifact = strongestSeatHasTarget ? Add(game, 0, 4, CardType.Artifact) : null;
        Permanent? lowArtifact = strongestSeatHasTarget ? Add(game, 0, 2, CardType.Artifact) : null;

        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                Permanent land = Prepare(seat);
                Assert.True(seat.Player.Policy.CastNext());
                Assert.True(land.Tapped);
                Assert.Empty(seat.Player.Hand);
            }
        });

        Assert.False(illegal.Removed);
        Assert.False(ownArtifact.Removed);
        Assert.Equal(!strongestSeatHasTarget, nextSeatArtifact.Removed);
        if (firstSeatArtifact is not null)
        {
            Assert.True(firstSeatArtifact.Removed);
            Assert.False(lowArtifact!.Removed);
        }
    }

    /// <summary>An illegal removal has no effect on either the sorcery-speed cast or its attempted mana payment.</summary>
    [Fact]
    public void NoLegalTargetKeepsSpellAndMana()
    {
        TableGame game = WithSpell(Removal("Destroy target creature you don't control."));
        Add(game, 2, 10);
        Add(game, 0, 5, CardType.Artifact, isCreature: false);

        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                Permanent land = Prepare(seat);
                Assert.False(seat.Player.Policy.CastNext());
                Assert.Equal(1, Assert.Single(seat.Player.Hand));
                Assert.False(land.Tapped);
                Assert.Equal(1, seat.Player.Mana.Available);
            }
        });
    }

    /// <summary>Even an instant stays in hand when it is another seat's turn.</summary>
    [Fact]
    public void TableRemovalWaitsForItsOwnMainPhase()
    {
        TableGame game = WithSpell(Removal("Destroy target creature."));
        Permanent target = Add(game, 0, 9);

        game.Run(default, seat =>
        {
            if (game.Turn == 2)
            {
                TableGame.Seat caster = game.Seats[2];
                Permanent land = Prepare(caster);
                Assert.False(caster.Player.Policy.CastNext());
                Assert.False(land.Tapped);
                Assert.False(target.Removed);
                Assert.Equal(1, Assert.Single(caster.Player.Hand));
            }
        });
    }

    /// <summary>Unsupported targeting appears as unread even when the shared profile recognizes removal.</summary>
    [Fact]
    public void UnsupportedRemovalIsUnreadAtTableOnly()
    {
        GoldfishCard spell = Removal("Destroy target tapped creature.");
        Assert.True(spell.IsTargetedRemoval);
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank], [spell, Land]);
        Assert.DoesNotContain(spell.Name, decks[2].UnmodelledCardNames);

        TableReport report = TableSimulator.Run(decks, new TableOptions { Games = 1 });

        Assert.Contains(spell.Name, report.Seats[2].UnmodelledCards);
    }

    /// <summary>A sweep requires twice the opposing power and removes the caster's commander as part of the batch.</summary>
    [Fact]
    public void SweeperIncludesCasterAndChargesCommanderTax()
    {
        GoldfishCard commander = Spell("Commander", 0) with { IsCreature = true, IsPermanent = true, Power = 3 };
        TableGame game = WithSpell(Removal("Destroy all creatures."), commander);
        Permanent enemy = Add(game, 0, 5);
        Permanent artifact = Add(game, 0, 0, CardType.Artifact, isCreature: false);
        int sweeperId = 1;

        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Permanent land = Prepare(seat);
            Assert.True(seat.Player.Cast(0));
            Assert.True(seat.Player.CommanderInPlay[0]);
            Assert.False(seat.Player.Policy.CastNext());
            Assert.False(land.Tapped);
            Permanent otherEnemy = Add(game, 3, 1);

            Assert.True(seat.Player.Policy.CastNext());
            Assert.DoesNotContain(sweeperId, seat.Player.Hand);
            Assert.True(land.Tapped);
            Assert.True(enemy.Removed);
            Assert.True(otherEnemy.Removed);
            Assert.False(artifact.Removed);
            Assert.False(seat.Player.CommanderInPlay[0]);
            Assert.Equal(2, seat.Player.Tax(0));
            Assert.Equal(1, seat.CommanderRemovals);
            Assert.Equal(1, seat.SweepersCast);
            Assert.Equal(new[] { 1, 0, 1, 1 }, game.Seats.Select(result => result.SweepersSuffered).ToArray());
        });
    }

    [Fact]
    public void CastsPermanentsWithUnreadRemovalWithoutLegalTargets()
    {
        GoldfishDeck profile = Profile(
            Card("Envoy", "Creature — Scout", "When this creature enters, destroy up to one target artifact or enchantment.", "{1}", 1)
                with { Power = "2", Toughness = "2" },
            Card("Survey Ship", "Artifact — Spacecraft", "Station\nWhen this spacecraft attacks, destroy target enchantment.", "{1}", 1),
            Card("Warden", "Legendary Creature — Scout", "When this creature enters, destroy target enchantment.", "{1}", 1)
                with { Power = "2", Toughness = "2" });
        GoldfishCard creature = profile.Library.Single(card => card.Name == "Envoy");
        GoldfishCard spacecraft = profile.Library.Single(card => card.Name == "Survey Ship");
        GoldfishCard commander = profile.Library.Single(card => card.Name == "Warden");
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([commander], [creature, spacecraft, Land, Land, Land]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true });

        game.Run(default, seat =>
        {
            if (game.Turn != 1 || seat.Position != 2)
            {
                return;
            }

            seat.Player.Hand.Clear();
            seat.Player.Hand.Add(1);
            seat.Player.Hand.Add(2);
            seat.Player.EnterLand(3, false);
            seat.Player.EnterLand(4, false);
            seat.Player.EnterLand(5, false);

            while (seat.Player.Policy.CastNext())
            {
            }

            Assert.Contains(seat.Player.Board, permanent => permanent.Card == creature);
            Assert.Contains(seat.Player.Board, permanent => permanent.Card == spacecraft);
            Assert.Contains(seat.Player.Board, permanent => permanent.Card == commander);
        });
    }

    private static GoldfishCard Removal(string text) =>
        Profile(Card("Table interaction", "Instant", text, "{1}", 1)).Library.Single(card => card.Name == "Table interaction");

    private static TableGame WithSpell(GoldfishCard spell, GoldfishCard? commander = null)
    {
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([commander ?? Blank], [spell, Land]);
        return new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true });
    }

    private static Permanent Prepare(TableGame.Seat seat)
    {
        seat.Player.Hand.Clear();
        seat.Player.Hand.Add(1);
        seat.Player.EnterLand(2, false);
        return seat.Player.Board[^1];
    }

    private static Permanent Add(TableGame game, int seat, int power, CardType extraType = CardType.None, bool isCreature = true)
    {
        var card = new GoldfishCard { Name = "Permanent", Power = power, IsPermanent = true, IsCreature = isCreature, Types = extraType };
        var permanent = new Permanent(card, -1, -1, false, false, power);
        game.Seats[seat].Player.Board.Add(permanent);
        return permanent;
    }
}
