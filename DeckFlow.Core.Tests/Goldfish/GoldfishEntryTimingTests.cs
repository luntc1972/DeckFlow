using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.SpockCardModelTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Entry count and source eligibility must apply to every kind of entry action.</summary>
public sealed class GoldfishEntryTimingTests
{
    /// <summary>Search and look rules repeat for both the original creature and its attacking copy.</summary>
    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(false, true, 2)]
    [InlineData(true, false, 1)]
    [InlineData(true, true, 2)]
    public void CopyAttacking_LegendaryCreature_RepeatsEachEntryAction(bool search, bool gandalf, int count)
    {
        var source = search ? Rutherford with { Rules = Seriema.Rules } : Rutherford;
        var player = Open(source, gandalf);
        Deploy(player, 2);
        Assert.Equal(count, Hits(player));

        player.CopyAttacking(player.Board.Single(p => p.Id == 2));

        Assert.Equal(2 * count, Hits(player));
    }

    /// <summary>Gandalf doubles the same search on a Spacecraft before and after stationing.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public void Resolve_SeriemaWithGandalf_FindsTwoLegendsWithoutCasting(int charge)
    {
        var player = Open(Seriema, true);
        Deploy(player, 2, charge);

        Assert.Equal(0, player.SpellsCastThisTurn);
        Assert.Equal(2, Hits(player));
    }

    /// <summary>An ordinary creature still gets one look on each entry.</summary>
    [Fact]
    public void CopyAttacking_NonlegendaryNonartifactWithGandalf_LooksOncePerEntry()
    {
        var player = Open(Rutherford with { IsLegendary = false }, true);
        Deploy(player, 2);
        Assert.Equal(1, Hits(player));

        player.CopyAttacking(player.Board.Single(p => p.Id == 2));

        Assert.Equal(2, Hits(player));
    }

    private static int Hits(GoldfishPlayer player) => player.Hand.Count(id => player.Card(id).Name == "Hit");

    private static void Deploy(GoldfishPlayer player, int id, int charge = 0)
    {
        player.Hand.Remove(id);
        player.Resolve(id, charge: charge);
    }

    private static GoldfishPlayer Open(GoldfishCard source, bool gandalf)
    {
        var leader = gandalf ? GoldfishStaticGrantTests.EntrySource : Creature("Other", 4) with { IsLegendary = true };
        var hit = Creature("Hit", 1) with { IsLegendary = true, Types = CardType.Artifact | CardType.Creature };
        var decks = Create();
        decks[2] = Deck([Blank], [leader, source, Blank, Blank, Blank, Blank, Blank, .. Enumerable.Repeat(hit, 24)]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var player = game.Seats[2].Player;
        player.Open();
        Deploy(player, 1);
        return player;
    }
}
