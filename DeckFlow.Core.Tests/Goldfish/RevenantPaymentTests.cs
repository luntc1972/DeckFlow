using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Tests.Goldfish.ChainedLifeLossTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableChosenSweepTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks Starving Revenant's optional payment at the table.</summary>
public sealed class RevenantPaymentTests
{
    private static readonly GoldfishCard Revenant = Profile(Card("Starving Revenant", "Creature — Spirit Horror",
        "When this creature enters, surveil 2. Then for each card you put on top of your library, you draw a card and you lose 3 life."
        + "\nDescend 8 — Whenever you draw a card, if there are eight or more permanent cards in your graveyard, target opponent loses 1 life and you gain 1 life.",
        "{2}{B}{B}", 4)).Library.Single(c => c.Name == "Starving Revenant");

    /// <summary>Keeps a card only when the pilot can survive paying for the draw before the Descend 8 life gain.</summary>
    [Theory]
    [InlineData(8, 1, 4, false, 4)]
    [InlineData(8, 1, 5, false, 5)]
    [InlineData(8, 1, 6, true, 2)]
    [InlineData(8, 2, 7, false, 7)]
    [InlineData(8, 2, 8, true, 2)]
    [InlineData(7, 1, 5, false, 5)]
    [InlineData(7, 1, 6, true, 2)]
    [InlineData(8, 0, 3, false, 3)]
    [InlineData(8, 0, 4, true, 2)]
    public void CastNext_RevenantSurveil_KeepsCardOnlyWhenPilotSurvives(
        int graveyardPermanents, int sheoldredCount, int startingLife, bool draws, double expectedLife)
    {
        const int landCount = 6;
        const int revenantId = 1;
        var swamp = BasicLand("Swamp", "B");
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank],
            [Revenant, .. Enumerable.Repeat(swamp, landCount), .. Enumerable.Repeat(swamp, graveyardPermanents + 2)]);
        GoldfishCard[] rivalBoard = [Sheoldred];
        for (int i = 0; i < sheoldredCount; i++)
        {
            decks[i] = Deck([Blank], rivalBoard);
        }

        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var caster = game.Seats[2];
        bool verified = false;
        game.Run(default, seat =>
        {
            if (seat != caster || game.Turn != 1)
            {
                return;
            }

            verified = true;
            var player = caster.Player;
            PrepareMana(player, landCount);
            player.MillFromTop(graveyardPermanents);
            Assert.Equal(graveyardPermanents, player.Graveyard.Count);
            Assert.Equal(graveyardPermanents == 8, player.HasDescendEight);

            var surveilled = player.Library[^2..].ToArray();
            Assert.All(surveilled, id => Assert.True(player.Card(id).IsLand));
            for (int i = 0; i < sheoldredCount; i++)
            {
                var rival = game.Seats[i].Player;
                rival.Hand.Remove(1);
                rival.Resolve(1);
            }

            caster.Life = startingLife;
            var rivals = game.Seats.Where(opponent => opponent != caster);
            double rivalsStartingLife = rivals.Sum(opponent => opponent.Life);
            int casts = player.SpellsCastThisTurn;
            Assert.Contains(revenantId, player.Hand);

            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());

            Assert.Equal(casts + 1, player.SpellsCastThisTurn);
            Assert.DoesNotContain(revenantId, player.Hand);
            Assert.Equal(expectedLife, caster.Life);
            Assert.Null(caster.Loss);
            Assert.Equal(draws ? 1 : 0, surveilled.Count(player.Hand.Contains));
            Assert.Equal(draws ? 1 : 2, surveilled.Count(player.Graveyard.Contains));
            Assert.Equal(rivalsStartingLife - (draws ? 1 : 0), rivals.Sum(opponent => opponent.Life));
        });
        Assert.True(verified);
    }

    /// <summary>Keeps a surveilled card only when the pilot can survive both draws in either order.</summary>
    [Theory]
    [InlineData(4, false, 3)]
    [InlineData(5, false, 4)]
    [InlineData(6, false, 5)]
    [InlineData(7, false, 6)]
    [InlineData(12, true, 7)]
    public void CastNext_RevenantAndSoulDraws_PaysOnlyWhenBothDrawsAreSurvivable(
        int startingLife, bool pays, double expectedLife)
    {
        const int landCount = 5;
        const int revenantId = 1;
        const int soulId = landCount + 2;
        var swamp = BasicLand("Swamp", "B");
        var soul = Read("Soul of the Harvest", "Creature — Elemental",
            "Trample\nWhenever another nontoken creature you control enters, you may draw a card.",
            "{4}{G}{G}", 6, 6, 6);
        GoldfishDeck[] decks = Create();
        decks[0] = Deck([Blank], [Sheoldred]);
        decks[2] = Deck([Blank],
            [Revenant, .. Enumerable.Repeat(swamp, landCount), soul, .. Enumerable.Repeat(swamp, 11)]);

        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var caster = game.Seats[2];
        bool verified = false;
        game.Run(default, seat =>
        {
            if (seat != caster || game.Turn != 1)
            {
                return;
            }

            verified = true;
            var player = caster.Player;
            PrepareMana(player, landCount);
            player.Resolve(soulId);
            var rival = game.Seats[0].Player;
            rival.Hand.Remove(1);
            rival.Resolve(1);
            player.MillFromTop(8);
            Assert.Equal(8, player.Graveyard.Count);
            Assert.True(player.HasDescendEight);

            // Either order uses the same top three cards for the two surveil slots and Soul's draw.
            var topCards = player.Library[^3..].ToArray();
            caster.Life = startingLife;
            int casts = player.SpellsCastThisTurn;

            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());

            Assert.Equal(casts + 1, player.SpellsCastThisTurn);
            Assert.Contains(player.Board, permanent => permanent.Id == revenantId);
            Assert.Null(caster.Loss);
            Assert.Equal(pays ? 2 : 1, topCards.Count(player.Hand.Contains));
            Assert.Equal(pays ? 1 : 2, topCards.Count(player.Graveyard.Contains));
            Assert.Equal(expectedLife, caster.Life);
        });
        Assert.True(verified);
    }

    /// <summary>Chooses Revenant's optional payment after Reanimate charges its mana value.</summary>
    [Theory]
    [InlineData(5, 1, 0)]
    [InlineData(6, 2, 0)]
    [InlineData(7, 3, 0)]
    [InlineData(8, 2, 1)]
    public void CastNext_ReanimateReturnsRevenant_PaysOnlyFromRemainingLife(
        int startingLife, int expectedLife, int cardsKept)
    {
        const int landCount = 6;
        const int revenantId = landCount + 2;
        var reanimate = Read("Reanimate", "Sorcery",
            "Put target creature card from a graveyard onto the battlefield under your control. You lose life equal to its mana value.",
            "{B}", 1);
        var swamp = BasicLand("Swamp", "B");
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank],
            [reanimate, .. Enumerable.Repeat(swamp, landCount), Revenant, .. Enumerable.Repeat(swamp, 10)]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var caster = game.Seats[2];
        bool verified = false;
        game.Run(default, seat =>
        {
            if (seat != caster || game.Turn != 1)
            {
                return;
            }

            verified = true;
            var player = caster.Player;
            PrepareMana(player, landCount);
            int revenantIndex = player.Library.IndexOf(revenantId);
            Assert.True(revenantIndex >= 0);
            player.SetAside(revenantIndex);
            player.Hand.Add(revenantId);
            player.DiscardCard(revenantId);
            player.MillFromTop(8);
            Assert.Equal(9, player.Graveyard.Count);
            Assert.True(player.HasDescendEight);
            var surveilled = player.Library[^2..].ToArray();

            caster.Life = startingLife;
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());

            Assert.DoesNotContain(1, player.Hand);
            Assert.Contains(player.Board, permanent => permanent.Id == revenantId);
            Assert.Null(caster.Loss);
            Assert.Equal(expectedLife, caster.Life);
            Assert.Equal(cardsKept, surveilled.Count(player.Hand.Contains));
            Assert.Equal(2 - cardsKept, surveilled.Count(player.Graveyard.Contains));
        });
        Assert.True(verified);
    }
}
