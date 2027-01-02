using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.SpockCardModelTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises the profiled pilot rules at the original model hooks.</summary>
public sealed class GoldfishCardRuleRuntimeTests
{
    private static GoldfishCard Artifact => Blank with { Name = "Artifact", IsPermanent = true, Types = CardType.Artifact };

    /// <summary>Looking consumes the same random stream as the following library shuffle.</summary>
    [Theory]
    [InlineData(3, -1, -1)]
    [InlineData(3, 1, 2)]
    [InlineData(9, 1, 3)]
    [InlineData(9, 6, 7)]
    public void Resolve_Rutherford_PreservesFirstHitBottomOrderAndNextShuffle(int remaining, int first, int next)
    {
        var (player, random, library) = OpenShuffled(Rutherford, remaining, i => i == first || i == next ? Artifact : Blank);
        int inspected = Math.Min(6, remaining);
        bool hit = first >= 0 && first < inspected;
        var bottom = library.TakeLast(inspected).Reverse().Where((_, i) => !hit || i != first).ToArray();
        random.Shuffle(bottom.AsSpan());
        var expected = bottom.Concat(library.SkipLast(inspected)).ToArray();

        player.Resolve(0);

        Assert.Equal(7 + (hit ? 1 : 0), player.Hand.Count);
        if (hit)
        {
            Assert.Equal(library[^(first + 1)], player.Hand.Last());
        }

        AssertOrderAndNextShuffle(player, random, expected);
    }

    /// <summary>Even a miss shuffles, and each successful search removes just one eligible card.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Resolve_Genesis_ShufflesRemainingLibraryOnce(bool basics)
    {
        var (player, random, library) = OpenShuffled(Genesis, 9, i => basics && i is 1 or 4 ? Land : Blank);
        player.Resolve(0);

        if (basics)
        {
            var land = Assert.Single(player.Board, p => p.Land);
            Assert.True(land.Tapped);
            Assert.Contains(land.Id, new[] { library[^2], library[^5] });
            library = library.Where(id => id != land.Id).ToArray();
        }
        else
        {
            Assert.DoesNotContain(player.Board, p => p.Land);
        }

        random.Shuffle(library.AsSpan());
        AssertOrderAndNextShuffle(player, random, library);
    }

    /// <summary>Artifact upgrade puts the Device into play without casting it. Landfall precedes the shuffle.</summary>
    [Fact]
    public void Upgrade_Genesis_PutsPlanetOntoBattlefieldTappedAndTriggersLandfall()
    {
        var planet = GoldfishCardProfilerTests.Profile(
            GoldfishCardProfilerTests.Card("Planet", "Land — Planet", "{T}: Add {C}.")).Library[0];
        var engine = Creature("Landfall", 1, new Effect(EffectKind.Draw, Trigger.Landfall, 1));
        var player = OpenOrdered([engine], [Genesis, Blank, planet, Blank]);
        Deploy(player, 1);
        player.Policy.Search.PutArtifactUpgrade(8);

        Assert.All(player.Board, permanent => Assert.Null(GoldfishPlayer.ModelFor(permanent.Card.Name)));
        Assert.Equal(0, player.SpellsCastThisTurn);
        var land = Assert.Single(player.Board, p => p.Land);
        Assert.True(land.Tapped);
        Assert.Equal(10, land.Id);
        Assert.Contains(9, player.Hand);
        Assert.Equal(11, player.TopCard);
    }

    /// <summary>Direct deployment keeps charge, fires the tutor once and bypasses Spacecraft cast triggers.</summary>
    [Fact]
    public void PutChargedSpacecraft_Seriema_FindsOneLegendWithoutCasting()
    {
        var legend = Creature("Legend", 1) with { IsLegendary = true };
        var player = OpenOrdered([Rutherford], [Blank, Blank, Blank, Blank, Blank, Blank, Seriema, legend, legend]);
        Deploy(player, 1);
        player.Policy.Search.PutChargedSpacecraft(player.Policy.Search.FindSpacecraft(), 7);

        Assert.Equal(0, player.SpellsCastThisTurn);
        Assert.Equal(0, player.Board[0].PowerCounters);
        Assert.Equal(7, player.Board[1].Charge);
        Assert.Single(player.Hand, id => player.Card(id).IsLegendary);
    }

    /// <summary>With no native card models, Rutherford still responds to a Spacecraft cast.</summary>
    [Fact]
    public void Cast_OnlyCuratedModels_TriggersOnSpacecraftOnly()
    {
        var player = OpenOrdered([Rutherford, Artifact, Seriema], [Blank, Blank]);
        Deploy(player, 1);
        Assert.All(player.Board, permanent => Assert.Null(GoldfishPlayer.ModelFor(permanent.Card.Name)));
        player.TakeFromOrigin(2);
        Assert.Equal(0, player.Board[0].PowerCounters);
        player.TakeFromOrigin(3);
        Assert.Equal(1, player.Board[0].PowerCounters);
    }

    /// <summary>Data becomes tied for strongest before the cast rule chooses the first creature.</summary>
    [Fact]
    public void Cast_MixedModels_DataWinsTieAndResearchCraftDraws()
    {
        var data = Creature("Lieutenant Commander Data", 1);
        var craft = Artifact with { Name = "Uthros Research Craft" };
        var player = OpenOrdered([data, Rutherford, craft, Seriema], [Blank, Blank, Blank, Blank, Blank, Blank, Blank]);
        Deploy(player, 1);
        Deploy(player, 2);
        Deploy(player, 3);
        player.Board[2].Charge = 3;
        player.TakeFromOrigin(4);

        Assert.Equal(2, player.Board[0].PowerCounters);
        Assert.Equal(0, player.Board[1].PowerCounters);
        Assert.Equal(4, player.Board[2].Charge);
        Assert.Contains(14, player.Hand);
    }

    /// <summary>After leaving the board, the same physical card enters again without a cast.</summary>
    [Fact]
    public void Blink_Rutherford_FindsOneArtifactPerEntry()
    {
        var player = OpenOrdered([Rutherford], [Artifact, Blank, Blank, Blank, Blank, Blank, Artifact, Artifact]);
        Deploy(player, 1);
        Assert.Contains(8, player.Hand);
        var first = Assert.Single(player.Board);
        player.RemoveFromBoard(first);
        player.Resolve(first.Id);

        Assert.NotSame(first, Assert.Single(player.Board));
        Assert.Equal(0, player.SpellsCastThisTurn);
        Assert.Contains(14, player.Hand);
        Assert.DoesNotContain(15, player.Hand);
    }

    private static void Deploy(GoldfishPlayer player, int id)
    {
        player.Hand.Remove(id);
        player.Resolve(id);
    }

    private static GoldfishPlayer OpenOrdered(GoldfishCard[] opening, GoldfishCard[] remaining)
    {
        var decks = Create();
        decks[2] = Deck([Blank], [.. opening, .. Enumerable.Repeat(Blank, 7 - opening.Length), .. remaining]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var player = game.Seats[2].Player;
        player.Open();
        return player;
    }

    // Arrange the desired library after Open without disabling subsequent shuffles.
    private static (GoldfishPlayer Player, Random Random, int[] Library) OpenShuffled(
        GoldfishCard source, int remaining, Func<int, GoldfishCard> fromTop)
    {
        var random = new Random(23);
        var order = Enumerable.Range(1, 60).Reverse().ToArray();
        random.Shuffle(order.AsSpan());
        var cards = Enumerable.Repeat(Blank, order.Length).ToArray();
        for (int i = 0; i < remaining; i++)
        {
            cards[order[remaining - 1 - i] - 1] = fromTop(i);
        }

        var deck = new GoldfishDeck([source], cards, []);
        var player = new GoldfishPlayer(Scripted().Seats[2], deck, new Random(23), new Random(17), 0,
            new GoldfishScript { KeepOpeningHand = true });
        player.Open();
        // The engine needs a full deck to open. Leave just the arranged bottom cards for this event.
        while (player.Library.Length > remaining)
        {
            player.RemoveTop();
        }
        Assert.Equal(order[..remaining], player.Library.ToArray());
        return (player, random, order[..remaining]);
    }

    private static void AssertOrderAndNextShuffle(GoldfishPlayer player, Random random, int[] expected)
    {
        Assert.Equal(expected, player.Library.ToArray());
        player.Shuffle();
        random.Shuffle(expected.AsSpan());
        Assert.Equal(expected, player.Library.ToArray());
    }
}
