using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Distribution, combo pressure, and prepared-deck reading checks.</summary>
public sealed class TableAnswerRunTests
{
    /// <summary>Four copies of the same deck have comparable win shares.</summary>
    [Theory]
    [InlineData(4000, 7)]
    public void EqualDecksHaveComparableShares(int games, int seed)
    {
        GoldfishDeck deck = new([Body("Fast attacker", 40, 1)], Enumerable.Repeat(Land, 60).ToArray(), []);
        TableReport report = TableSimulator.Run([deck, deck, deck, deck], new TableOptions { Games = games, Seed = seed });

        Assert.Equal(games, report.Games);
        double average = report.Seats.Average(seat => seat.WinRate);
        Assert.True(average > 0);
        Assert.All(report.Seats, seat => Assert.InRange(seat.WinRate, average - .04, average + .04));
        AssertShares(report);
    }

    /// <summary>A fast combo beats creatures, and three decks with counters reduce that advantage.</summary>
    [Theory]
    [InlineData(100, 7)]
    public void CounterspellsReduceTheFastComboWinShare(int games, int seed)
    {
        GoldfishCard first = Body("First", 0, 1);
        GoldfishCard last = Body("Last", 0, 1);
        GoldfishDeck combo = new([first, last], Enumerable.Repeat(Island, 60).ToArray(), [new GoldfishCombo([first.Name, last.Name])]);
        GoldfishCard threat = Body("Large creature", 40, 5);
        GoldfishCard counter = Interaction("Counter target spell.");
        GoldfishDeck creatures = new([threat], Enumerable.Repeat(Island, 60).ToArray(), []);
        GoldfishDeck withCounters = new([threat], Enumerable.Repeat(Island, 42).Concat(Enumerable.Repeat(counter, 18)).ToArray(), []);
        var options = new TableOptions { Games = games, Seed = seed };

        TableReport baseline = TableSimulator.Run([combo, creatures, creatures, creatures], options);
        TableReport answered = TableSimulator.Run([combo, withCounters, withCounters, withCounters], options);

        Assert.True(baseline.Seats[0].ComboWins > .5);
        Assert.True(answered.Seats[0].ComboWins < baseline.Seats[0].ComboWins);
        Assert.True(answered.Seats[0].CombosStopped > 0);
        Assert.Equal(answered.Seats.Sum(seat => seat.SpellsCountered), answered.Seats.Sum(seat => seat.CounterspellsUsed), 10);
        Assert.Equal(3 * baseline.Seats[0].ComboWins, baseline.Seats.Skip(1).Sum(seat => seat.ComboLosses), 10);
        AssertShares(baseline);
        AssertShares(answered);
    }

    /// <summary>Every seat casting a card from a deck prepared with a saved reading gets its effect.</summary>
    [Fact]
    public void SharedSavedReadingAppliesToEachSeat()
    {
        GoldfishDeck original = Profile(Card("Shared blessing", "Sorcery", "Choose a color.", "{1}", 1));
        GoldfishReadingResult readings = GoldfishReadingReader.Read("""
            [{"card":"Shared blessing","line":"Choose a color.","outcome":"effects",
              "effects":[{"kind":"lifeGain","trigger":"resolution","amount":3}]}]
            """);
        Assert.Empty(readings.Errors);
        GoldfishReadingApplication applied = GoldfishReadingApplicator.Apply(original, readings);
        Assert.Single(applied.AppliedReadings);
        Assert.Empty(applied.Warnings);

        int card = applied.Deck.Commanders.Count + Array.FindIndex(applied.Deck.Library.ToArray(), candidate => candidate.Name == "Shared blessing");
        var game = Game([applied.Deck, applied.Deck, applied.Deck, applied.Deck]);
        int cast = 0;
        game.Run(default, seat =>
        {
            if (game.Round == 1)
            {
                seat.Player.Hand.Clear();
                seat.Player.Hand.Add(card);
                Assert.True(seat.Player.Cast(card));
                Assert.Equal(43d, seat.Life);
                cast++;
            }
        });
        Assert.Equal(4, cast);
    }

    /// <summary>Paying for a ritual with no legal target does not count as casting it, including during a combo.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectedRitualPaymentIsNotCastingProgress(bool combo)
    {
        GoldfishCard ritual = Interaction("Destroy target creature.") with { RitualMana = new Mana(ManaColor.Blue, 3) };
        GoldfishCard payoff = Body("Payoff", 2, 2);
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[2] = Deck([Blank], [ritual, payoff, Island],
            combo ? [new GoldfishCombo([payoff.Name])] : []);
        Game(decks).Run(default, seat =>
        {
            if (seat.OwnTurns != 1 || seat.Position != 2)
            {
                return;
            }

            var land = Prepare(seat, 1, 3);
            seat.Player.Hand.Add(2);
            Assert.Equal(GoldfishCastResult.None, seat.Player.Policy.CastNext());
            Assert.True(land.Tapped);
            Assert.Equal(new[] { 1, 2 }, seat.Player.Hand);
        });
    }

    /// <summary>The first commander cast and a winning combo release the reserve for the ritual that funds them.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FirstCommanderCastOrComboReleasesRitualReserve(bool combo)
    {
        GoldfishCard ritual = Spell("Ritual", 1) with { RitualMana = new Mana(ManaColor.Blue, 3) };
        GoldfishCard payoff = Body("Payoff", 2, 2);
        GoldfishDeck[] decks = TableTestDecks.Create();
        var hand = new[] { Interaction("Counter target spell."), ritual, Island };
        decks[2] = combo ? Deck([Blank], [.. hand, payoff], new GoldfishCombo([payoff.Name])) : Deck([payoff], hand);
        TableGame game = Game(decks);
        game.Run(default, seat =>
        {
            if (seat.OwnTurns != 4 || seat.Position != 2)
            {
                return;
            }

            Prepare(seat, 1, 3);
            seat.Player.Hand.Add(2);
            if (combo)
            {
                seat.Player.Hand.Add(4);
            }

            Assert.NotNull(seat.Player.Policy.TableReserve());
            Assert.Equal(GoldfishCastResult.Progress, seat.Player.Policy.CastNext());
            if (combo)
            {
                Assert.Equal(GoldfishCastResult.Progress, seat.Player.Policy.CastNext());
                Assert.Same(seat, game.Winner);
            }

            Assert.Contains(seat.Player.Board, permanent => permanent.Id == (combo ? 4 : 0));
            Assert.Equal(1, Assert.Single(seat.Player.Hand));
        });
    }

    /// <summary>Checks that all seat win rates plus the no-result share account for every game.</summary>
    private static void AssertShares(TableReport report) =>
        Assert.Equal(1d, report.Seats.Sum(seat => seat.WinRate) + report.NoResultShare, 10);
}
