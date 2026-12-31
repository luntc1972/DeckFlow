#nullable enable

using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishActivationAndSearchTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnyPlayerTriggerTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises opponent-search rewards from Oracle text and JSON readings at a table.</summary>
public sealed class OpponentSearchRuleTests
{
    private const string SearchText = "Search your library for a card, put that card into your hand, then shuffle.";

    /// <summary>Wan Shi Tong gains a counter and draws exactly once for a rival's search.</summary>
    [Theory]
    [InlineData(1, true, 1)]
    [InlineData(0, true, 0)]
    [InlineData(1, false, 0)]
    public void Shuffle_WanShiTongObservesLibraryAction_OnlyRewardsRivalSearch(int position, bool searched, int rewards)
    {
        var wan = Profile(Card("Wan Shi Tong, Librarian", "Legendary Creature — Bird Spirit",
            "Flash\nFlying, vigilance\nWhen Wan Shi Tong enters, put X +1/+1 counters on him. Then draw half X cards, rounded down.\nWhenever an opponent searches their library, put a +1/+1 counter on Wan Shi Tong and draw a card.",
            "{X}{U}{U}", 2)).Library[0];
        var tutor = Tutor();
        var game = OpenTable([wan, tutor], [tutor]);
        var observer = game.Seats[0].Player;
        PutIntoPlay(observer, 1);
        var permanent = Assert.Single(observer.Board);
        int counters = permanent.PowerCounters;
        int hand = observer.Hand.Count;

        if (searched)
        {
            Search(game.Seats[position], position == 0 ? 2 : 1);
        }
        else
        {
            game.Seats[position].Player.Shuffle(searchedLibrary: false);
        }

        Assert.Equal((counters + rewards, hand + rewards), (permanent.PowerCounters, observer.Hand.Count));
    }

    /// <summary>Archivist of Oghma continues to gain one life and draw once for a rival search.</summary>
    [Fact]
    public void Resolve_RivalTutorWithArchivist_GainsOneLifeAndDrawsOneCard()
    {
        var archivist = Profile(Card("Archivist of Oghma", "Creature — Halfling Cleric",
            "Flash\nWhenever an opponent searches their library, you gain 1 life and draw a card.",
            "{1}{W}", 2)).Library[0];
        var game = OpenTable([archivist], [Tutor()]);
        var observer = game.Seats[0];
        PutIntoPlay(observer.Player, 1);
        var before = ArchivistTotals(observer);

        Search(game.Seats[1], 1);

        Assert.Equal((before.Life + 1, before.Hand + 1), ArchivistTotals(observer));
    }

    /// <summary>A JSON reading can grant a source counter, life and a card for an opponent's search.</summary>
    [Fact]
    public void Read_OpponentSearchReading_RewardsControllerAtTable()
    {
        const string name = "Fixture search listener";
        const string line = "Whenever an opponent searches their library, put a +1/+1 counter on this creature, you gain 1 life, and draw a card.";
        var deck = Profile(Card(name, "Creature", line, "{0}", 0));
        var rules = GoldfishReadingReader.Read($$"""
            [{"card":"{{name}}","line":"{{line}}","outcome":"effects",
              "effects":[{"kind":"selfCounters","trigger":"opponentSearches","amount":1},
                         {"kind":"lifeGain","trigger":"opponentSearches","amount":1},
                         {"kind":"draw","trigger":"opponentSearches","amount":1}]}]
            """);
        Assert.Empty(rules.Errors);
        var applied = GoldfishReadingApplicator.Apply(deck, rules, table: true);
        Assert.Empty(applied.Warnings);
        Assert.Single(applied.AppliedReadings);
        var listener = Assert.Single(applied.Deck.Library, card => card.Name == name);
        var game = OpenTable([listener], [Tutor()]);
        var observer = game.Seats[0];
        PutIntoPlay(observer.Player, 1);
        var permanent = Assert.Single(observer.Player.Board);
        var before = ArchivistTotals(observer);
        int counters = permanent.PowerCounters;

        Search(game.Seats[1], 1);

        Assert.Equal((counters + 1, before.Life + 1, before.Hand + 1),
            (permanent.PowerCounters, observer.Life, observer.Player.Hand.Count));
    }

    /// <summary>Profiles a deterministic search that moves one library card to hand.</summary>
    private static GoldfishCard Tutor()
    {
        var tutor = Profile(Card("Demonic Tutor", "Sorcery", SearchText, "{1}{B}", 2)).Library[0];
        Assert.NotNull(tutor.Search);
        return tutor;
    }

    /// <summary>Resolves the tutor and checks that it searched successfully.</summary>
    private static void Search(TableGame.Seat seat, int tutorId)
    {
        var player = seat.Player;
        seat.MainPhase = true;
        Assert.True(player.Hand.Remove(tutorId));
        int library = player.Library.Length;
        int hand = player.Hand.Count;

        player.Resolve(tutorId);

        Assert.Equal(library - 1, player.Library.Length);
        Assert.Equal(hand + 1, player.Hand.Count);
    }
}
