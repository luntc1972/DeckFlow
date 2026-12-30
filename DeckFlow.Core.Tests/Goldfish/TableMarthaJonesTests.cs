using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Martha Jones makes Clue sacrifices matter before table combat.</summary>
public sealed class TableMarthaJonesTests
{
    private static readonly GoldfishCard Martha = ReadMartha();

    /// <summary>Martha creates a playable Clue on entry.</summary>
    [Fact]
    public void Resolve_MarthaEnters_CreatesClue()
    {
        TableGame game = Game();
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            active.Player.Resolve(0);
            Assert.Equal(1, active.Player.ResourceTokenCount(GoldfishTokenType.Clue));
        });
    }

    /// <summary>A precombat Clue makes Martha and one chosen ally pass actual blockers.</summary>
    [Fact]
    public void PlayOwnTurn_MarthaCanSpendClueBeforeCombat_BypassesBothBlockers()
    {
        TableGame game = Game();
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = active.Player;
            Assert.Contains(Martha.Effects, effect => effect.Kind == EffectKind.MarthaClueEvasion);
            var martha = new GoldfishPlayer.Permanent(Martha, 0, 0, false, false, 3);
            player.Board.Add(martha);
            var ally = new GoldfishCard { Name = "Ally", Types = CardType.Creature, IsCreature = true, Power = 4, Toughness = 4 };
            var second = new GoldfishPlayer.Permanent(ally, -1, 0, false, false, 4);
            player.Board.Add(second);
            player.MakeTokens(GoldfishTokenType.Clue, 1);
            player.EnterLand(1, false);
            player.EnterLand(2, false);

            var defender = game.Seats[1];
            defender.Life = 7;
            foreach (var opponent in game.Seats.Where(seat => seat != active))
            {
                GoldfishEffects.CreateToken(opponent.Player, 10);
                GoldfishEffects.CreateToken(opponent.Player, 10);
            }

            player.PlayOwnTurn();

            Assert.True(martha.TemporaryUnblockable);
            Assert.True(second.TemporaryUnblockable);
            Assert.True(martha.Tapped);
            Assert.True(second.Tapped);
            Assert.Equal(TableLossCause.Combat, defender.Loss?.Cause);
            Assert.Equal(0, player.ResourceTokenCount(GoldfishTokenType.Clue));
        });
    }

    /// <summary>Profiles Martha Jones with the printed Clue and attack-related abilities used in the fixture.</summary>
    private static GoldfishCard ReadMartha()
    {
        var card = Card("Martha Jones", "Legendary Creature",
            "Woman Who Walked the Earth — When Martha Jones enters, investigate.\n"
            + "Whenever you sacrifice a Clue, Martha Jones and up to one other target creature can't be blocked this turn.\n"
            + "Doctor's companion", "{2}{U}", 3);
        card = card with { Power = "3", Toughness = "2" };
        return Assert.Single(Profile(card).Library, item => item.Name == "Martha Jones");
    }

    /// <summary>Creates a deterministic table for the Martha Jones interaction cases.</summary>
    private static TableGame Game()
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Martha], [Land, Land]);
        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
    }
}
