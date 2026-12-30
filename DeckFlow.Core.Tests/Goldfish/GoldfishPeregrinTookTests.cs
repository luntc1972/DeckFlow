using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises Took's additional Food replacement and Food sacrifice.</summary>
public sealed class GoldfishPeregrinTookTests
{
    private static readonly GoldfishCard Took = Read("Peregrin Took", "Legendary Creature — Halfling Citizen",
        "If one or more tokens would be created under your control, those tokens plus an additional Food token are created instead."
        + "\nSacrifice three Foods: Draw a card.", "{2}{G}");
    private static readonly GoldfishCard Academy = Read("Academy Manufactor", "Artifact Creature",
        "If you would create a Clue, Food, or Treasure token, instead create one of each.", "{3}");

    /// <summary>A batch only gets one additional Food, and a tapped batch also creates tapped Food.</summary>
    [Fact]
    public void MakeTokens_LiveTook_AddsOneFoodPerArtifactBatch()
    {
        GoldfishPlayer player = CreatePlayer();
        player.MakeTokens(GoldfishTokenType.Clue, 3);
        player.MakeTokens(GoldfishTokenType.Clue, 0);
        player.MakeTokens(GoldfishTokenType.Treasure, 2, tapped: true);

        Assert.Equal(3, player.ResourceTokenCount(GoldfishTokenType.Clue));
        Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Food));
        Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        Assert.Single(player.Board, piece => piece.ResourceToken == GoldfishTokenType.Food && piece.Tapped);
    }

    /// <summary>A multi-creature creation event gives one Food along with all three creatures.</summary>
    [Fact]
    public void ApplyEffect_LiveTook_AddsOneFoodToCreatureBatch()
    {
        GoldfishPlayer player = CreatePlayer();
        GoldfishEffects.ApplyEffect(player, new Effect(EffectKind.Tokens, Trigger.Resolution, 3) { TokenPower = 1 }, null);

        Assert.Equal(3, player.Board.Count(piece => piece.Id == -1 && piece.Creature));
        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Food));
    }

    /// <summary>Each instruction to investigate is a separate token creation event.</summary>
    [Fact]
    public void ApplyEffect_LiveTook_ReplacesEachInvestigation()
    {
        GoldfishPlayer player = CreatePlayer();
        GoldfishEffects.ApplyEffect(player, new Effect(EffectKind.InvestigateFromCounters, Trigger.SelfCountersAdded, 0), null, 3);

        Assert.Equal(3, player.ResourceTokenCount(GoldfishTokenType.Clue));
        Assert.Equal(3, player.ResourceTokenCount(GoldfishTokenType.Food));
    }

    /// <summary>Took adds the Food before Manufactor replaces each eligible artifact in the event.</summary>
    [Fact]
    public void MakeTokens_LiveTookAndAcademy_UsesOneLegalReplacementOrder()
    {
        GoldfishPlayer player = CreatePlayer(withAcademy: true);
        player.MakeTokens(GoldfishTokenType.Treasure, 2, tapped: true);

        Assert.Equal(3, player.ResourceTokenCount(GoldfishTokenType.Clue));
        Assert.Equal(3, player.ResourceTokenCount(GoldfishTokenType.Food));
        Assert.Equal(3, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        Assert.Equal(9, player.Board.Count(piece => piece.ResourceToken.HasValue && piece.Tapped));
    }

    /// <summary>The activated draw sacrifices three real Food tokens even when they are tapped.</summary>
    [Theory]
    [InlineData(2, 0)]
    [InlineData(1, 2)]
    public void Activate_LiveTook_DrawsOnlyAfterThreeFoodPayment(int original, int remaining)
    {
        GoldfishPlayer player = CreatePlayer();
        player.MakeTokens(GoldfishTokenType.Food, original, tapped: true);
        int hand = player.Hand.Count;

        player.Policy.Activate();

        Assert.Equal(hand + (remaining == 0 ? 1 : 0), player.Hand.Count);
        Assert.Equal(remaining, player.ResourceTokenCount(GoldfishTokenType.Food));
    }

    /// <summary>Starts the player with the selected Food and token fixture cards.</summary>
    private static GoldfishPlayer CreatePlayer(bool withAcademy = false)
    {
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        GoldfishPlayer player = new GoldfishGame(Deck([Took], [withAcademy ? Academy : Blank]), null, 1, 0,
            new GoldfishStatistics(), script).Player!;
        player.Open();
        player.Board.Add(new GoldfishPlayer.Permanent(Took, 0, 0, false, false, 2, 0));
        if (withAcademy)
        {
            player.Board.Add(new GoldfishPlayer.Permanent(Academy, -9, 0, false, false, 1, 0));
        }

        return player;
    }

    /// <summary>Profiles the supplied Oracle wording for a Food engine test.</summary>
    private static GoldfishCard Read(string name, string type, string oracle, string cost) =>
        Assert.Single(GoldfishCardProfilerTests.Profile(GoldfishCardProfilerTests.Card(name, type, oracle, cost, 3) with
        {
            Power = "2",
            Toughness = "3",
        }).Library, card => card.Name == name);
}
