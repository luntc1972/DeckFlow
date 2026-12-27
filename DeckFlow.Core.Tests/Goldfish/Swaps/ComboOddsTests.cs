using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Tests.Goldfish.Swaps;

public sealed class ComboOddsTests
{
    private static readonly GoldfishCard A = new() { Name = "A", Types = CardType.Creature, ManaValue = 2 };
    private static readonly GoldfishCard B = new() { Name = "B", Types = CardType.Artifact, ManaValue = 3 };
    private static readonly GoldfishCard Filler = new() { Name = "Filler" };
    private static readonly GoldfishCard TutorCard = new() { Name = "Tutor", Search = new(CardType.None, null, Destination.Hand) };

    [Fact]
    public void TwoCardComboMatchesExactOdds()
    {
        var deck = Deck([Filler], [A, B, .. Enumerable.Repeat(Filler, 96)]);
        var result = Measure(deck, [[A.Name, B.Name]], games: 100_000);
        var ten = Assert.Single(result.Rows, row => row.CardsSeen == 10);
        Assert.InRange(ten.Natural, 90d / 9506 - 0.001, 90d / 9506 + 0.001);
        Assert.Equal(ten.Natural, ten.WithTutors);
    }

    [Fact]
    public void CommanderPieceIsAlwaysSeen()
    {
        var result = Measure(Deck([A], Copies(B)), [["a", "b"]]);
        Assert.All(result.Rows, row => Assert.Equal((1d, 1d), (row.Natural, row.WithTutors)));
    }

    [Fact]
    public void OneTutorCannotFindTwoPieces()
    {
        var deck = Deck([TutorCard], [A, B, .. Enumerable.Repeat(Filler, 58)]);
        var result = Measure(deck, [[A.Name, B.Name]], [TutorCard.Name]);
        var sawEitherPiece = Measure(deck, [[A.Name], [B.Name]]);

        Assert.Equal(sawEitherPiece.Rows.Select(row => row.Natural), result.Rows.Select(row => row.WithTutors));
    }

    [Fact]
    public void OverlappingTutorsAreMatchedInEitherOrder()
    {
        var narrow = TutorCard with { Name = "Narrow", Search = new(CardType.Creature, null, Destination.Hand) };
        GoldfishCard[] library = [A, B, .. Enumerable.Repeat(Filler, 58)];
        var broadFirst = Measure(Deck([TutorCard, narrow], library), [[A.Name, B.Name]], [TutorCard.Name, narrow.Name]);
        var narrowFirst = Measure(Deck([narrow, TutorCard], library), [[A.Name, B.Name]], [narrow.Name, TutorCard.Name]);
        Assert.All(broadFirst.Rows, row => Assert.Equal(1d, row.WithTutors));
        Assert.Equal(broadFirst.Rows.ToArray(), narrowFirst.Rows.ToArray());
    }

    [Fact]
    public void CuttingTheOnlyPieceKeepsTheBeforeOdds()
    {
        var before = Deck([A], Copies(B));
        var after = Deck([A], Copies(Filler));
        IReadOnlyList<IReadOnlyList<string>> combos = [[A.Name, B.Name]];
        var original = Measure(before, combos);
        Assert.All(original.Rows, row => Assert.Equal(1d, row.Natural));
        Assert.All(Measure(after, combos).Rows, row => Assert.Equal((0d, 0d), (row.Natural, row.WithTutors)));
        Assert.Equal(original.Rows.ToArray(), Measure(before, combos).Rows.ToArray());
    }

    [Fact]
    public void UnreadTutorIsNamedNotCounted()
    {
        var unread = TutorCard with { Lines = [new("Unread.", GoldfishLineStatus.Unread)] };
        var result = Measure(Deck([unread], Copies(A)), [[A.Name]], [unread.Name, "TUTOR"]);
        Assert.Empty(result.TutorsCounted);
        Assert.Equal(unread.Name, Assert.Single(result.TutorsNotCounted));
    }

    [Fact]
    public void XCostTutorIsNamedNotCounted()
    {
        var xTutor = TutorCard with { CastingCost = GoldfishCostParser.Parse("{X}{G}") };
        var result = Measure(Deck([xTutor], Copies(A)), [[A.Name]], [xTutor.Name]);
        Assert.Empty(result.TutorsCounted);
        Assert.Equal(xTutor.Name, Assert.Single(result.TutorsNotCounted));
    }

    [Fact]
    public void OwnerTargetsCountAnUnreadTutor()
    {
        var unread = TutorCard with { Search = null, Lines = [new("Unread.", GoldfishLineStatus.Unread)] };
        var result = Measure(Deck([unread], [A, .. Enumerable.Repeat(Filler, 59)]), [[A.Name]], [unread.Name],
            new Dictionary<string, IReadOnlyList<string>> { ["tutor"] = ["a"] });
        Assert.Equal(unread.Name, Assert.Single(result.TutorsCounted));
        Assert.Empty(result.TutorsNotCounted);
        Assert.All(result.Rows, row => Assert.Equal(1d, row.WithTutors));
    }

    [Fact]
    public void SelfSwapGivesTheSameOdds()
    {
        GoldfishCard[] library = [A, B, .. Enumerable.Repeat(Filler, 58)];
        var first = Measure(Deck([Filler], library), [[A.Name, B.Name]]);
        var second = Measure(Deck([Filler], [.. library]), [[A.Name, B.Name]]);
        Assert.Equal(first.Rows.ToArray(), second.Rows.ToArray());
    }

    [Fact]
    public void ParsedSearchHonoursTypeAndManaValue()
    {
        var tutor = TutorCard with { Search = new(CardType.Creature, 2, Destination.Hand) };
        var tooExpensive = A with { Name = "Expensive", ManaValue = 3 };
        var wrongType = B with { ManaValue = 2 };
        var deck = Deck([tutor], [A, tooExpensive, wrongType, .. Enumerable.Repeat(Filler, 57)]);

        Assert.All(Measure(deck, [[A.Name]], [tutor.Name]).Rows, row => Assert.Equal(1d, row.WithTutors));
        foreach (var piece in new[] { tooExpensive, wrongType })
        {
            Assert.All(Measure(deck, [[piece.Name]], [tutor.Name]).Rows, row => Assert.Equal(row.Natural, row.WithTutors));
        }
    }

    [Fact]
    public void NoCombosGivesZeroRows()
    {
        var result = Measure(Deck([TutorCard], Copies(Filler)), [], [TutorCard.Name, "Unknown"]);
        Assert.Equal(new[] { 7, 10, 13, 16 }, result.Rows.Select(row => row.CardsSeen));
        Assert.All(result.Rows, row => Assert.Equal((0d, 0d), (row.Natural, row.WithTutors)));
        Assert.Equal(TutorCard.Name, Assert.Single(result.TutorsCounted));
        Assert.Equal("Unknown", Assert.Single(result.TutorsNotCounted));
    }

    private static GoldfishCard[] Copies(GoldfishCard card) => Enumerable.Repeat(card, 60).ToArray();

    private static GoldfishDeck Deck(IReadOnlyList<GoldfishCard> commanders, IReadOnlyList<GoldfishCard> library) =>
        new(commanders, library, []);

    private static ComboOddsResult Measure(GoldfishDeck deck, IReadOnlyList<IReadOnlyList<string>> combos,
        IReadOnlyList<string>? tutors = null, IReadOnlyDictionary<string, IReadOnlyList<string>>? targets = null,
        int games = 1_000) =>
        ComboOdds.Measure(deck, combos, tutors ?? [], targets ?? new Dictionary<string, IReadOnlyList<string>>(), 812, games);
}
