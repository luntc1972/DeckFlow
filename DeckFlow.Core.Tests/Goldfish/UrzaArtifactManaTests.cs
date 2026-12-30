using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Urza grants one shared, physical artifact tap source.</summary>
public sealed class UrzaArtifactManaTests
{
    // Isolate the tap grant so a newly created Construct cannot supply an extra mana.
    private static readonly GoldfishCard ManaGrant = Profile(Card("Artifact mana fixture", "Legendary Creature",
        "Tap an untapped artifact you control: Add {U}.", "{2}{U}{U}", 4)).Library.Single(card => card.Name == "Artifact mana fixture");

    /// <summary>Verifies that Urza can tap fresh controlled artifacts for blue while leaving a Clue on the battlefield.</summary>
    [Fact]
    public void Pay_UrzaTapsFreshOwnedArtifactsAndKeepsClueInPlay()
    {
        GoldfishCard construct = Profile(Card("Construct", "Artifact Creature — Construct", "", "{2}", 2))
            .Library.Single(card => card.Name == "Construct");
        TableGame game = Setup(construct);
        game.Run(default, active =>
        {
            GoldfishPlayer player = game.Seats[0].Player;
            if (game.Turn == 1)
            {
                player.Resolve(1);
                player.Resolve(2);
                player.MakeTokens(GoldfishTokenType.Clue, 1);
                game.Seats[1].Player.MakeTokens(GoldfishTokenType.Food, 1);

                var creature = player.Board.Single(piece => piece.Id == 2);
                Assert.False(player.Ready(creature));
                Assert.False(player.Mana.Pay(Colors(ManaColor.Blue, ManaColor.Blue, ManaColor.Blue), spend: false));
                Assert.True(player.Mana.Pay(Colors(ManaColor.Blue, ManaColor.Blue)));
                Assert.True(creature.Tapped);
                Assert.True(Assert.Single(player.Board, piece => piece.ResourceToken == GoldfishTokenType.Clue).Tapped);
                Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Clue));
                player.Remove(player.Board.Single(piece => piece.Id == 1));
            }
            else if (game.Turn == 5)
            {
                Assert.False(player.Mana.Pay(Colors(ManaColor.Blue), spend: false));
            }
        });
    }

    /// <summary>Verifies that one tap cannot pay through both Urza and Sol Ring's own mana ability.</summary>
    [Fact]
    public void Pay_UrzaAndSolRing_CannotSpendBothModesOfOneTap()
    {
        GoldfishCard ring = Profile(Card("Sol Ring", "Artifact", "{T}: Add {C}{C}.", "{1}", 1) with
        {
            ProducedMana = ["C"],
        }).Library.Single(card => card.Name == "Sol Ring");
        TableGame game = Setup(ring);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = active.Player;
            player.Resolve(1);
            player.Resolve(2);

            Assert.True(player.Mana.Pay(Colors(ManaColor.Colorless, ManaColor.Colorless), spend: false));
            Assert.False(player.Mana.Pay(Colors(ManaColor.Blue, ManaColor.Colorless), spend: false));
            Assert.True(player.Mana.Pay(Colors(ManaColor.Blue)));
            Assert.Equal(0, player.Mana.Available);
        });
    }

    /// <summary>Jaheira and Urza share one token tap, and a Treasure is sacrificed only when needed for its color.</summary>
    [Theory]
    [InlineData(false, ManaColor.Green, true)]
    [InlineData(false, ManaColor.Blue, true)]
    [InlineData(true, ManaColor.Blue, true)]
    [InlineData(true, ManaColor.Red, false)]
    public void Pay_JaheiraAndUrza_ShareOnePhysicalTokenSource(bool treasure, ManaColor color, bool stays)
    {
        GoldfishTokenType type = treasure ? GoldfishTokenType.Treasure : GoldfishTokenType.Clue;
        TableGame game = Setup(GoldfishJaheiraTests.Jaheira);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = active.Player;
            player.Resolve(1);
            player.Resolve(2);
            player.MakeTokens(type, 1);

            Assert.False(player.Mana.Pay(Colors(ManaColor.Blue, ManaColor.Green), spend: false));
            Assert.True(player.Mana.Pay(Colors(color)));
            Assert.Equal(stays ? 1 : 0, player.ResourceTokenCount(type));
            Assert.False(player.Mana.Pay(Colors(ManaColor.Green), spend: false));
            if (stays)
            {
                Assert.True(Assert.Single(player.Board, piece => piece.ResourceToken == type).Tapped);
            }
        });
    }

    /// <summary>Converts the fixture mana into its color representation for assertions.</summary>
    private static Cost Colors(params ManaColor[] colors) => new()
    {
        Symbols = colors.Select(color => new Symbol(color, 0)).ToArray(),
    };

    /// <summary>Starts the table fixture with Urza and the specified artifact mana sources.</summary>
    private static TableGame Setup(GoldfishCard other)
    {
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [ManaGrant, other]);
        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
    }
}
