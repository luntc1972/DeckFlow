using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Conditional artifact mana respects the actual battlefield and planned payments.</summary>
public sealed class ConditionalManaTests
{
    private static readonly GoldfishCard Amber = ProfileCard(Card("Mox Amber", "Legendary Artifact",
        "{T}: Add one mana of any color among legendary creatures and planeswalkers you control.", "{0}") with
    {
        ProducedMana = ["W", "U", "B", "R", "G"],
    });
    private static readonly GoldfishCard Opal = ProfileCard(Card("Mox Opal", "Legendary Artifact",
        "Metalcraft — {T}: Add one mana of any color. Activate only if you control three or more artifacts.", "{0}") with
    {
        ProducedMana = ["W", "U", "B", "R", "G"],
    });
    private static readonly GoldfishCard Relic = ProfileCard(Card("Relic", "Legendary Artifact", "", "{G}", 1));
    private static readonly GoldfishCard Doctor = ProfileCard(Card("Doctor", "Legendary Creature — Human", "", "{2}{G}{U}", 4)
        with
    {
        ColorIdentity = ["G", "U", "B"],
    });
    private static readonly GoldfishCard Walker = ProfileCard(Card("Walker", "Legendary Planeswalker — Test", "", "{R}", 1));

    /// <summary>Verifies that Mox Amber uses colors from eligible permanents controlled by the pilot.</summary>
    [Fact]
    public void Available_MoxAmber_TracksOnlyEligibleControlledPermanentColors()
    {
        TableGame game = Setup(Amber, Relic, Doctor, Walker);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = active.Player;
            player.Resolve(1);
            player.Resolve(2);
            Assert.Equal(0, player.Mana.Available);
            player.Resolve(3);
            player.Resolve(4);
            Assert.True(player.Mana.Pay(Colored(ManaColor.Blue), spend: false));
            Assert.True(player.Mana.Pay(Colored(ManaColor.Red), spend: false));
            Assert.False(player.Mana.Pay(Colored(ManaColor.Black), spend: false));

            player.Remove(player.Board.Single(piece => piece.Id == 3));
            Assert.False(player.Mana.Pay(Colored(ManaColor.Blue), spend: false));
            Assert.True(player.Mana.Pay(Colored(ManaColor.Red)));
            Assert.Equal(0, player.Mana.Available);
        });
    }

    /// <summary>Verifies that Mox Opal counts the pilot's artifact tokens toward metalcraft.</summary>
    [Fact]
    public void Available_MoxOpal_TracksOwnArtifactsIncludingResourceTokens()
    {
        TableGame game = Setup(Opal, Relic);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = active.Player;
            player.Resolve(1);
            player.Resolve(2);
            game.Seats[1].Player.MakeTokens(GoldfishTokenType.Food, 1);
            Assert.Equal(0, player.Mana.Available);

            player.MakeTokens(GoldfishTokenType.Food, 1, tapped: true);
            Assert.True(player.Mana.Pay(Colored(ManaColor.Blue), spend: false));
            Assert.True(player.TrySacrificeTokens(GoldfishTokenType.Food, 1));
            Assert.False(player.Mana.Pay(Colored(ManaColor.Blue), spend: false));
        });
    }

    /// <summary>Verifies that payment uses Mox Opal before sacrificing the Treasure needed to keep metalcraft and an answer reserve.</summary>
    [Fact]
    public void Pay_OpalWouldLoseMetalcraft_UsesOpalAndPreservesTreasureForTheAnswer()
    {
        TableGame game = Setup(Opal, Relic);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = active.Player;
            player.Resolve(1);
            player.Resolve(2);
            player.MakeTokens(GoldfishTokenType.Treasure, 1);

            Assert.True(player.Mana.Pay(new Cost { Generic = 1 }, reserve: Colored(ManaColor.Blue)));
            Assert.True(player.Board.Single(piece => piece.Id == 1).Tapped);
            Assert.Equal(1, player.Mana.Treasure);
        });
    }

    /// <summary>Constructs the test's colored mana cost.</summary>
    private static Cost Colored(ManaColor color) => new() { Symbols = [new Symbol(color, 0)] };

    /// <summary>Profiles a fixture card with the stated Oracle text and types.</summary>
    private static GoldfishCard ProfileCard(DeckFlow.Core.Manabase.ScryfallCardData data) =>
        Profile(data).Library.Single(card => card.Name == data.Name);

    /// <summary>Starts the table and positions the fixture cards for a conditional-mana check.</summary>
    private static TableGame Setup(params GoldfishCard[] cards)
    {
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], cards);
        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
    }
}
