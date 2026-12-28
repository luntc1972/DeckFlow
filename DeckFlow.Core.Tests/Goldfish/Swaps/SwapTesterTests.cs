using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class SwapTesterTests
{
    private const int Bracket = 3;
    private const int Seed = 71;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BatchesReproduceOneLongRun(bool withOpponents)
    {
        var deck = AttackerDeck(20);
        var options = new GoldfishOptions { Games = 1_000, Seed = Seed, RivalDelay = 4, Brackets = withOpponents ? [Bracket] : [] };
        var profile = withOpponents ? PodProfile.ForBracket(Bracket) : null;
        var report = GoldfishSimulator.Run(deck, options);
        var whole = withOpponents ? Assert.Single(report.Pods) : report.Solo;
        var batches = Enumerable.Range(0, 4).Select(batch => GoldfishSimulator.SimulateSetting(
            deck, options with { Games = 250, FirstGame = batch * 250 }, profile, 4, default)).ToArray();

        Assert.Equal(whole.Wins, (batches.Sum(p => p.Wins.Combo), batches.Sum(p => p.Wins.Combat),
            batches.Sum(p => p.Wins.CommanderDamage), batches.Sum(p => p.Wins.Drain)));
        Assert.Equal(whole.Losses, (batches.Sum(p => p.Losses.RivalWin), batches.Sum(p => p.Losses.LifeTotal)));
        for (int turn = 0; turn < whole.CumulativeWins.Count; turn++)
        {
            Assert.Equal(whole.CumulativeWins[turn], batches.Average(p => p.CumulativeWins[turn]), 12);
        }

        Assert.Equal(whole.WinRate, GoldfishSimulator.SimulateSetting(deck, options, profile, 4, default).WinRate);
        if (profile is not null)
        {
            var lineup = new GoldfishSimulator.OpponentLineup(profile, options);
            for (int batch = 0; batch < batches.Length; batch++)
            {
                var statistics = new GoldfishStatistics();
                for (int game = batch * 250; game < (batch + 1) * 250; game++)
                {
                    GoldfishWipeTally.Play(deck, profile, Seed, game, statistics, null, 4, lineup.Draw(game));
                }

                var expected = new PodResult(Bracket, statistics, null, null, 4, randomPod: true);
                Assert.Equal(Snapshot(expected), Snapshot(batches[batch]));
            }
        }
    }

    [Fact]
    public void SameDeckGivesExactlyZero()
    {
        var deck = AttackerDeck(20);
        var result = Measure(deck, [new("same", deck)]);
        var measurement = result.Confirmed["same"];
        var zero = new SwapDifference(0, 0);

        Assert.Equal(zero, result.Screened["same"]);
        Assert.Equal(zero, measurement.Headline);
        Assert.Equal(zero, measurement.CappedWinTurn);
        int delay = Assert.IsType<int>(result.OpponentDelay);
        int[] expectedDelays = [.. new[] { 0, Math.Max(0, delay - 2), delay, Math.Min(8, delay + 2) }.Distinct()];
        Assert.Equal(expectedDelays, measurement.Opponents.Select(opponent => opponent.Delay));
        Assert.All(measurement.Opponents, opponent => Assert.Equal(zero, opponent.WinRate));
    }

    [Fact]
    public void Run_EquivalentLandRename_LeavesPairedMeasurementsIdentical()
    {
        var land = new GoldfishCard
        {
            Name = "Alpha Island",
            IsLand = true,
            HasLandFace = true,
            IsBasicLand = true,
            EntersUntapped = true,
            Types = CardType.Land,
            LandMana = new(ManaColor.Blue, 1),
            LandTypes = ManaColor.Blue,
        };
        var ramp = Spell("Basic land search", 0) with { LandsToBattlefield = 1, SearchesBasicLandsOnly = true };
        var attacker = AttackerDeck().Library[0];
        var current = new GoldfishDeck([Blank],
            [land, land with { Name = "Middle Island" }, .. Enumerable.Repeat(ramp, 20),
                .. Enumerable.Repeat(attacker, 4), .. Enumerable.Repeat(Blank, 34)], []);
        var renamed = new GoldfishDeck(current.Commanders,
            [land with { Name = "Zeta Island" }, .. current.Library.Skip(1)], []);
        var variant = new SwapVariant("rename", renamed);
        var zero = new SwapDifference(0, 0);

        var result = Measure(current, [variant]);
        var confirmation = result.Confirmed[variant.Id];
        Assert.Equal(zero, result.Screened[variant.Id]);
        Assert.Equal(zero, confirmation.Headline);
        Assert.Equal(zero, confirmation.CappedWinTurn);
        Assert.NotEmpty(confirmation.Opponents);
        Assert.All(confirmation.Opponents, opponent => Assert.Equal(zero, opponent.WinRate));
        Assert.NotNull(confirmation.Before);
        Assert.Equivalent(confirmation.Before, confirmation.After, strict: true);

        var standalone = SwapTester.Confirm(current, variant, result.HeadlineTurn, result.OpponentDelay,
            Bracket, Seed, 5, default);
        Assert.Equal(zero, standalone.Headline);
        Assert.Equal(zero, standalone.CappedWinTurn);
        Assert.All(standalone.Opponents, opponent => Assert.Equal(zero, opponent.WinRate));

        var contribution = SwapTester.MeasureContribution(current, renamed, current, result.HeadlineTurn,
            Bracket, Seed, 5, default);
        Assert.Equal(new SwapContribution(zero, zero), contribution);
    }

    [Fact]
    public void Run_RenameBreaksNamedTutor_ReportsLoss()
    {
        var attacker = AttackerDeck().Library[0] with { CastingCost = new() { IsPayable = false } };
        var tutor = Spell("Named tutor", 0) with
        {
            Search = new Tutor(CardType.Creature, null, Destination.Battlefield) { CardName = attacker.Name },
        };
        var current = new GoldfishDeck([Blank],
            [attacker, .. Enumerable.Repeat(tutor, 20), .. Enumerable.Repeat(Blank, 39)], []);
        var renamed = new GoldfishDeck(current.Commanders,
            [attacker with { Name = "Renamed attacker" }, .. current.Library.Skip(1)], []);

        var result = Measure(current, [new("rename", renamed)]);

        Assert.True(result.Screened["rename"].IsLoss);
        Assert.True(result.Confirmed["rename"].Headline.IsLoss);
    }

    [Fact]
    public void SameSeedGivesSameResult()
    {
        var deck = NoWinDeck();
        SwapVariant[] variants = [new("attacker", AttackerDeck())];

        Assert.Equal(Snapshot(Measure(deck, variants)), Snapshot(Measure(deck, variants)));
    }

    [Fact]
    public void BetterCardIsAGain()
    {
        var result = Measure(NoWinDeck(), [new("attacker", AttackerDeck())]);

        Assert.True(result.Confirmed["attacker"].Headline.IsGain);
        Assert.True(result.Confirmed["attacker"].CappedWinTurn.IsLoss);
    }

    [Fact]
    public void ContributionSeparatesTheOutgoingAndIncomingSpeed()
    {
        var current = new GoldfishDeck([Blank with { Name = "Commander" }], NoWinDeck().Library, []);
        var attacker = AttackerDeck().Library[0];
        var incoming = new GoldfishDeck(current.Commanders, [.. current.Library.Take(59), attacker], []);
        var baseline = Assert.IsType<GoldfishDeck>(SwapTester.ContributionBaseline(current, [Blank.Name]));

        Assert.Equal(current.Library.Count, baseline.Library.Count);
        Assert.Equal(current.Library.Take(59), baseline.Library.Take(59));
        Assert.False(baseline.Library[^1].CastingCost.IsPayable);
        Assert.False(baseline.Library[^1].IsLand);

        var contribution = SwapTester.MeasureContribution(current, incoming, baseline, 10, Bracket, Seed, 5, default);

        Assert.False(contribution.Outgoing.IsGain);
        Assert.True(contribution.Incoming.IsGain);
    }

    [Fact]
    public void EquallyStrongCardsHaveEqualContributions()
    {
        var current = AttackerDeck();
        var attacker = current.Library[0];
        var incoming = new GoldfishDeck(current.Commanders,
            [attacker with { Name = "Replacement" }, .. current.Library.Skip(1)], []);
        var baseline = Assert.IsType<GoldfishDeck>(SwapTester.ContributionBaseline(current, [attacker.Name]));

        var contribution = SwapTester.MeasureContribution(current, incoming, baseline, 10, Bracket, Seed, 5, default);

        Assert.True(contribution.Outgoing.IsGain);
        Assert.Equal(contribution.Outgoing, contribution.Incoming);
    }

    [Fact]
    public void ContributionBaselineCannotWinWithTheRemovedComboPiece()
    {
        var piece = Spell("Piece", 0) with { IsPermanent = true, Types = CardType.Artifact };
        var partner = piece with { Name = "Partner" };
        var current = new GoldfishDeck([Blank], [piece, .. Enumerable.Repeat(partner, 59)],
            [new GoldfishCombo([piece.Name, partner.Name])]);
        var baseline = Assert.IsType<GoldfishDeck>(SwapTester.ContributionBaseline(current, [piece.Name]));

        Assert.Empty(baseline.Combos);
        var result = Measure(baseline, [new("combo", current)]);
        Assert.True(result.Confirmed["combo"].Headline.IsGain);
        Assert.All(result.Confirmed["combo"].SoloBefore.CumulativeWins, wins => Assert.Equal(0d, wins));
        Assert.Null(SwapTester.ContributionBaseline(current, [Blank.Name]));
    }

    [Fact]
    public void MarginUsesBatchDifferences()
    {
        // Ten 1-point and ten 3-point gains have mean 2 points and squared deviations summing to .002.
        var difference = SwapDifference.From(Enumerable.Repeat(.01, 10).Concat(Enumerable.Repeat(.03, 10)).ToArray());

        Assert.Equal(.02, difference.Mean, 12);
        Assert.Equal(2.093 * Math.Sqrt(.002 / 19) / Math.Sqrt(20), difference.Margin, 12);
        Assert.False(new SwapDifference(.02, .02).IsGain);
        Assert.False(new SwapDifference(-.02, .02).IsLoss);
    }

    [Fact]
    public void HeadlineTurnIsNearestHalfAndEarlierOnTies()
    {
        Assert.Equal(2, SwapTester.HeadlineTurn([0, 9, 11, 18], 20));
        Assert.Equal(3, SwapTester.HeadlineTurn([0, 5, 11, 18], 20));
        Assert.Equal(5, SwapTester.HeadlineTurn([0, 0, 0, 0, 0], 20));
        Assert.Equal(4, SwapTester.HeadlineTurn([0, 0, 0, 1, 1], 20));
    }

    [Fact]
    public void Run_NoBaselineWins_StillMeasuresNormalPaceConfirmation()
    {
        var deck = NoWinDeck();
        var variant = new SwapVariant("attacker", AttackerDeck(60));
        var result = Measure(deck, [variant]);

        Assert.Null(result.OpponentDelay);
        var normal = Assert.Single(result.Confirmed[variant.Id].Opponents);
        Assert.Equal(0, normal.Delay);
        Assert.True(normal.WinRate.IsGain);
    }

    [Theory]
    [InlineData(null, new[] { 0 })]
    [InlineData(0, new[] { 0, 2 })]
    [InlineData(1, new[] { 0, 1, 3 })]
    [InlineData(2, new[] { 0, 2, 4 })]
    [InlineData(4, new[] { 0, 2, 4, 6 })]
    [InlineData(8, new[] { 0, 6, 8 })]
    public void Confirm_ScreenedDelay_MeasuresNormalPaceAndDistinctSensitivityDelays(int? delay, int[] expectedDelays)
    {
        var deck = NoWinDeck();

        var result = SwapTester.Confirm(deck, new("same", deck), 6, delay, Bracket, Seed, 5, default);

        Assert.Equal(expectedDelays, result.Opponents.Select(opponent => opponent.Delay));
    }

    [Fact]
    public void HealthEqualsASingleGoldfishRun()
    {
        var deck = AttackerDeck(20);
        SwapVariant[] variants = [new("slower", AttackerDeck(5)), new("blank", NoWinDeck())];
        var result = Measure(deck, variants);
        int delay = Assert.IsType<int>(result.OpponentDelay);
        var options = new GoldfishOptions { Health = true, Games = 100, Brackets = [Bracket], RivalDelay = delay, Seed = Seed };

        var report = GoldfishSimulator.Run(deck, options);
        Assert.NotNull(report.Health);
        Assert.Equal(variants.Length, result.Confirmed.Count);
        foreach (var variant in variants)
        {
            var measurement = result.Confirmed[variant.Id];
            var variantReport = GoldfishSimulator.Run(variant.Deck, options);
            Assert.NotNull(variantReport.Health);
            Assert.Equal(Snapshot(report.Health with { Wipes = [] }), Snapshot(measurement.Before));
            Assert.Equal(Snapshot(variantReport.Health with { Wipes = [] }), Snapshot(measurement.After));
            Assert.Equal(report.Solo.Games, measurement.SoloBefore.Games);
            Assert.Equal(report.Solo.Wins, measurement.SoloBefore.Wins);
            Assert.Equal(report.Solo.CumulativeWins.Select(rate => Math.Round(rate * report.Solo.Games)),
                measurement.SoloBefore.CumulativeWins);
        }
    }

    [Fact]
    public void SixVariantsConfirmFive()
    {
        var deck = NoWinDeck();
        SwapVariant[] variants = [.. Enumerable.Range(0, 5).Select(i => new SwapVariant(i.ToString(), deck)),
            new("attacker", AttackerDeck())];
        var result = Measure(deck, variants);

        Assert.Equal(5, result.Confirmed.Count);
        Assert.Equal(6, result.Screened.Count);
        Assert.Contains("attacker", result.Confirmed.Keys);
    }

    [Theory]
    [InlineData(4, 4, 2)]
    [InlineData(5, 1, 4)]
    [InlineData(5, 0, 5)]
    public void ConfirmationPrefersSwapsThatPreserveInteraction(int losingCount, int otherCount, int confirmedLosingCount)
    {
        var deck = NoWinDeck();
        var losing = Enumerable.Range(1, losingCount)
            .Select(i => new SwapVariant($"losing-{i}", AttackerDeck(i * 8)) { LosesInteraction = true })
            .ToArray();
        var others = Enumerable.Range(1, otherCount).Select(i => new SwapVariant($"other-{i}", deck)).ToArray();

        var result = Measure(deck, [.. losing, .. others]);

        var expectedLosing = otherCount == 0
            ? losing
            : losing.OrderByDescending(variant => result.Screened[variant.Id].Mean).Take(confirmedLosingCount).ToArray();
        Assert.Equal(5, result.Confirmed.Count);
        if (otherCount == 0)
            Assert.Equal(losing.Select(variant => variant.Id), result.Confirmed.Keys);
        else
            Assert.Equal(expectedLosing.Select(variant => variant.Id),
                result.Confirmed.Keys.Where(id => id.StartsWith("losing-", StringComparison.Ordinal)));
        Assert.Equal(others.Take(5 - confirmedLosingCount).Select(variant => variant.Id),
            result.Confirmed.Keys.Where(id => id.StartsWith("other-", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(1, true)]
    public void InvalidFirstGameIsRejected(int firstGame, bool learn)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            GoldfishSimulator.Run(NoWinDeck(), new() { Games = 100, FirstGame = firstGame, Learn = learn }));
    }

    private static SwapTestResult Measure(GoldfishDeck deck, SwapVariant[] variants) =>
        SwapTester.Run(deck, variants, Bracket, Seed, 20, 5, default);

    private static GoldfishDeck NoWinDeck() => new([Blank], Enumerable.Repeat(Blank, 60).ToArray(), []);

    private static GoldfishDeck AttackerDeck(int copies = 1)
    {
        var attacker = Spell("Attacker", 0) with
        {
            IsPermanent = true,
            IsCreature = true,
            Types = CardType.Creature,
            Power = 120,
            HasHaste = true,
        };
        return new GoldfishDeck([Blank], [.. Enumerable.Repeat(attacker, copies), .. Enumerable.Repeat(Blank, 60 - copies)], []);
    }
}
