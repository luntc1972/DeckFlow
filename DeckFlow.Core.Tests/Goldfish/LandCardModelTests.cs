using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises utility land entry, resource and discard interactions.</summary>
public sealed class LandCardModelTests
{
    /// <summary>A tapped outpost has no entry choice. Two earlier lands enable the life mode.</summary>
    [Theory]
    [InlineData(1, 40)]
    [InlineData(2, 42)]
    public void EnterLand_FederationOutpost_ChecksPreviousLandCount(int others, int life)
    {
        Play([Land with { Name = "Federation Outpost" }, Land, Land], player =>
        {
            for (int i = 0; i < others; i++)
            {
                player.EnterLand(i + 2);
            }

            player.EnterLand(1);
            Assert.Equal(others < 2, player.Board[^1].Tapped);
            Assert.Equal(life, player.Driver.Life);
        });
    }

    /// <summary>Surveilling a spare land uses the graveyard, with no discard event.</summary>
    [Fact]
    public void EnterLand_ShadowyBackstreet_BuriesSpareLand()
    {
        Play([Land with { Name = "Shadowy Backstreet" }, Land, Land, Land, Land, Land, Land, Land], player =>
        {
            int remaining = player.Library.Length;
            player.EnterLand(1);
            Assert.Equal(remaining - 1, player.Library.Length);
            Assert.Equal(0, player.DiscardManaActivations);
        });
    }

    /// <summary>The Shire needs both a spare creature and two mana from elsewhere.</summary>
    [Fact]
    public void Activate_ShireWithResources_TapsCreatureAndMakesFood()
    {
        Play([Land with { Name = "The Shire" }, Creature("Helper", 1) with { IsLegendary = true }], player =>
        {
            player.Resolve(2);
            player.EnterLand(1);
            player.Mana.Float(new Mana(ManaColor.Green, 2));
            player.Policy.Activate();
            Assert.True(player.Board[0].Tapped);
            Assert.True(player.Board[1].Tapped);
            Assert.Equal(1, player.TokenCount(GoldfishTokenType.Food));
        });
    }

    /// <summary>Supplies a fixed opener to a single scripted turn.</summary>
    private static void Play(GoldfishCard[] library, Action<GoldfishPlayer> check)
    {
        var decks = Create();
        decks[2] = Deck([Blank], library);
        TableGame game = new(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        bool invoked = false;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                check(seat.Player);
                invoked = true;
            }
        });
        Assert.True(invoked);
    }
}
