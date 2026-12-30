using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises Jaheira's resource-token mana and reserve accounting.</summary>
public sealed class GoldfishJaheiraTests
{
    internal static readonly GoldfishCard Jaheira = Assert.Single(GoldfishCardProfilerTests.Profile(
        GoldfishCardProfilerTests.Card("Jaheira, Friend of the Forest", "Legendary Creature — Human Elf Druid",
            "Tokens you control have \"{T}: Add {G}.\""
            + "\nChoose a Background (You can have a Background as a second commander.)", "{2}{G}", 3)
        with
        {
            Power = "2",
            Toughness = "3",
        }).Library, card => card.Name == "Jaheira, Friend of the Forest");

    /// <summary>Only untapped eligible tokens can fund green. Paying taps the exact token and leaves it in play.</summary>
    [Fact]
    public void Pay_JaheiraTapsUntappedClueNotTappedFoodOrNewCreature()
    {
        GoldfishPlayer player = CreatePlayer();
        player.MakeTokens(GoldfishTokenType.Clue, 1);
        player.MakeTokens(GoldfishTokenType.Food, 1, tapped: true);
        GoldfishPlayer.Permanent creature = GoldfishEffects.CreateToken(player, 1);

        Assert.False(player.Mana.Pay(Color(ManaColor.Green, 2), spend: false));
        Assert.True(player.Mana.Pay(Color(ManaColor.Green)));
        GoldfishPlayer.Permanent clue = Assert.Single(player.Board, source => source.ResourceToken == GoldfishTokenType.Clue);
        Assert.True(clue.Tapped);
        Assert.False(creature.Tapped);
        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Clue));
        Assert.False(player.Mana.Pay(Color(ManaColor.Green)));
    }

    /// <summary>A Treasure cannot fund two costs and is kept only when its granted green ability pays.</summary>
    [Theory]
    [InlineData(ManaColor.Green, 1)]
    [InlineData(ManaColor.Blue, 0)]
    public void Pay_JaheiraTreasureUsesOnlyOneManaAbility(ManaColor color, int remaining)
    {
        GoldfishPlayer player = CreatePlayer();
        player.MakeTokens(GoldfishTokenType.Treasure, 1);

        Assert.False(player.Mana.Pay(Color(ManaColor.Green, 2), spend: false));
        Assert.True(player.Mana.Pay(Color(color)));
        Assert.Equal(remaining, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        Assert.False(player.Mana.Pay(Color(ManaColor.Green)));
        if (remaining > 0)
        {
            Assert.True(Assert.Single(player.Board, source => source.ResourceToken == GoldfishTokenType.Treasure).Tapped);
        }
    }

    /// <summary>Preserves mana for a held answer even when many individual token sources are available.</summary>
    [Fact]
    public void Pay_ManyPhysicalTokenSources_PreservesTheAnswerReserve()
    {
        const int sources = 90_000;
        GoldfishPlayer player = CreatePlayer();
        player.MakeTokens(GoldfishTokenType.Clue, sources);
        Cost green = Color(ManaColor.Green);

        Assert.True(player.Mana.Pay(green, reserve: green));
        Assert.Equal(sources, player.ResourceTokenCount(GoldfishTokenType.Clue));
        Assert.Single(player.Board, piece => piece.Tapped && piece.ResourceToken == GoldfishTokenType.Clue);
        Assert.True(player.Mana.Pay(green, spend: false));
    }

    /// <summary>Builds a test cost for the requested colored symbols.</summary>
    private static Cost Color(ManaColor color, int quantity = 1) =>
        new() { Symbols = Enumerable.Repeat(new Symbol(color), quantity).ToArray() };

    /// <summary>Creates a player with the specified token-mana fixtures.</summary>
    private static GoldfishPlayer CreatePlayer()
    {
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        GoldfishPlayer player = new GoldfishGame(Deck([Jaheira], [Blank]), null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        player.Board.Add(new GoldfishPlayer.Permanent(Jaheira, 0, 0, false, false, Jaheira.Power, 0));
        return player;
    }
}
