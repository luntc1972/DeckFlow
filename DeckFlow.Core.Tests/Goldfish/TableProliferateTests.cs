using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies the modeled proliferate replacement and reports the uncovered Storm clause.</summary>
public sealed class TableProliferateTests
{
    private static readonly GoldfishCard Tekuthal = Assert.Single(GoldfishCardProfilerTests.Profile(
        GoldfishCardProfilerTests.Card("Tekuthal, Inquiry Dominus", "Legendary Creature — Phyrexian Horror",
            "Flying\nIf you would proliferate, proliferate twice instead."
            + "\n{1}{U/P}{U/P}, Remove three counters from among other artifacts, creatures, and planeswalkers you control:"
            + " Put an indestructible counter on Tekuthal. ({U/P} can be paid with either {U} or 2 life.)", "{2}{U}{U}", 4)
        with
        {
            Power = "3",
            Toughness = "5",
        }).Library, card => card.Name == "Tekuthal, Inquiry Dominus");
    private static readonly GoldfishCard Plan = Assert.Single(GoldfishCardProfilerTests.Profile(
        GoldfishCardProfilerTests.Card("Contentious Plan", "Sorcery", "Proliferate.\nDraw a card.", "{1}{U}", 2)).Library, card => card.Name == "Contentious Plan");

    /// <summary>Radstorm retains the ordinary proliferate action alongside the storm trigger.</summary>
    [Fact]
    public void Profile_Radstorm_CombinesStormWithOneProliferateEffect()
    {
        GoldfishCard radstorm = Assert.Single(GoldfishCardProfilerTests.Profile(
            GoldfishCardProfilerTests.Card("Radstorm", "Instant",
                "Storm (When you cast this spell, copy it for each spell cast before it this turn.)\n"
                + "Proliferate. (Choose any number of permanents and/or players, then give each another counter of each kind already there.)",
                "{3}{U}", 4)).Library, card => card.Name == "Radstorm");

        Assert.Equal(EffectKind.Proliferate, Assert.Single(radstorm.Effects).Kind);
        Assert.Equal(GoldfishCardStatus.Full, radstorm.ReadingStatus);
        Assert.Contains(radstorm.Lines, line => line.Text == "Storm" && !line.NeedsReading);
    }

    /// <summary>The actual printed replacement doubles one proliferate action, preserving poison and counter eligibility.</summary>
    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public void Resolve_ContentiousPlan_UsesLiveTekuthalReplacement(bool tekuthalSurvives, int increase)
    {
        Assert.Contains(Tekuthal.Effects, effect => effect.Kind == EffectKind.DoubleProliferate);
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Tekuthal, Plan]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript
        {
            KeepDeckOrder = true,
            KeepOpeningHand = true,
        });
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = seat.Player;
            player.Resolve(1);
            if (!tekuthalSurvives)
            {
                player.Remove(Assert.Single(player.Board));
            }

            GoldfishCard creature = Spell("Test creature", 0) with
            {
                IsCreature = true,
                IsPermanent = true,
                Types = CardType.Creature,
                Power = 1,
                Toughness = 1,
            };
            var seeded = new GoldfishPlayer.Permanent(creature, -10, game.Turn, false, false, 2) { PowerCounters = 1 };
            var unseeded = new GoldfishPlayer.Permanent(creature, -11, game.Turn, false, false, 1);
            player.Board.AddRange([seeded, unseeded]);
            game.Seats[1].Poison = 8;
            game.Seats[2].Poison = 1;
            int hand = player.Hand.Count;

            player.Resolve(2);

            Assert.Equal(8 + increase, game.Seats[1].Poison);
            Assert.Equal(1 + increase, game.Seats[2].Poison);
            Assert.Equal(0, game.Seats[3].Poison);
            Assert.Equal(tekuthalSurvives, game.Seats[1].Loss is { Cause: TableLossCause.Poison });
            Assert.Equal(1 + increase, seeded.PowerCounters);
            Assert.Equal(0, unseeded.PowerCounters);
            Assert.Equal(hand + 1, player.Hand.Count);
        });
    }
}
