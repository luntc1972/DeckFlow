using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises actual card resolution across a four-seat game.</summary>
public sealed class CounselCardModelTests
{
    /// <summary>A controlled creature entering under Authority triggers its opponent's gain.</summary>
    [Fact]
    public void Resolve_AuthorityOfTheConsuls_TapsEnemyAndGainsLife()
    {
        Check(Read("Authority of the Consuls", "Enchantment",
            "Creatures your opponents control enter tapped.\nWhenever a creature an opponent controls enters, you gain 1 life.", "{W}"),
            (game, seat) =>
            {
                seat.Player.Resolve(1);
                game.Seats[0].Player.Resolve(1);
                Assert.True(game.Seats[0].Player.Board.Single().Tapped);
                Assert.Equal(41, seat.Life);
            });
    }

    /// <summary>The controller gains life for every actual storm copy.</summary>
    [Fact]
    public void Resolve_TendrilsAfterTwoSpells_DrainsSix()
    {
        Check(Read("Tendrils of Agony", "Sorcery", "Target player loses 2 life and you gain 2 life.\nStorm", "{2}{B}{B}"),
            (game, seat) =>
            {
                var player = seat.Player;
                player.TakeFromOrigin(2);
                player.TakeFromOrigin(3);
                player.TakeFromOrigin(1);
                player.Resolve(1);
                Assert.Equal(46, seat.Life);
                Assert.Equal(114, game.Seats.Where(s => s != seat).Sum(s => s.Life));
            });
    }

    /// <summary>Reanimation removes its target from the graveyard so it cannot return twice.</summary>
    [Fact]
    public void Resolve_Reanimate_ReturnsDiscardedCreatureAndPaysLife()
    {
        Check(Read("Reanimate", "Sorcery", "Put target creature card from a graveyard onto the battlefield under your control. You lose life equal to that card's mana value.", "{B}"),
            (game, seat) =>
            {
                var player = seat.Player;
                player.DiscardCard(2);
                player.Resolve(1);
                Assert.Equal(2, Assert.Single(player.Board).Id);
                Assert.Equal(37, seat.Life);
            });
    }

    /// <summary>Revenge uses its six-mana half in this mode and only halves one opponent.</summary>
    [Fact]
    public void Resolve_Revenge_DoublesLifeAndHalvesOneOpponent()
    {
        Check(Read("Revival // Revenge", "Sorcery", "Return target creature card with mana value 3 or less from your graveyard to the battlefield.", "{W/B}{W/B}"),
            (game, seat) =>
            {
                seat.Player.Resolve(1);
                Assert.Equal(80, seat.Life);
                Assert.Single(game.Seats, s => s.Life == 20);
            });
    }

    /// <summary>Life-lock and phasing last until the next untap without recording a death.</summary>
    [Fact]
    public void Resolve_TeferisProtection_PhasesAndFreezesLife()
    {
        Check(Read("Teferi's Protection", "Instant", "Until your next turn, your life total can't change and you gain protection from everything. All permanents you control phase out.\nExile Teferi's Protection.", "{2}{W}"),
            (game, seat) =>
            {
                seat.Player.Resolve(2);
                var original = Assert.Single(seat.Player.Board);
                seat.Player.Resolve(1);
                Assert.Empty(seat.Player.Board);
                seat.Player.Driver.DamageSelf(5);
                Assert.Equal(40, seat.Life);
                TableGame.ReturnPhasedCreatures(seat);
                Assert.Same(original, Assert.Single(seat.Player.Board));
                seat.Player.Driver.DamageSelf(5);
                Assert.Equal(35, seat.Life);
            });
    }

    /// <summary>Profiles one card from its rules text.</summary>
    private static GoldfishCard Read(string name, string type, string text, string cost) =>
        Profile(Card(name, type, text, cost, 1)).Library.Single(c => c.Name == name);

    /// <summary>Runs the first main phase with fixed hand order.</summary>
    private static void Check(GoldfishCard card, Action<TableGame, TableGame.Seat> verify)
    {
        var decks = Create();
        decks[2] = Deck([Blank], [card, Body("Test creature", 3, 3) with { ManaValue = 3 }, Blank]);
        decks[0] = Deck([Blank], [Body("Other creature", 2, 2)]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                verify(game, seat);
            }
        });
    }
}
