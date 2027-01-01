using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies reproducible paired simulations, aligned slot evidence, and swap confirmation outcomes.</summary>
public sealed class SwapTesterTests
{
    private const int Bracket = 3;
    private const int Seed = 71;

    /// <summary>Compares results from separate batches with the same cases run in one simulation.</summary>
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
        const int headlineTurn = 6;
        var batchWins = new bool[options.Games];
        var batches = Enumerable.Range(0, 4).Select(batch => GoldfishSimulator.SimulatePairedSetting(
            deck, options with { Games = 250, FirstGame = batch * 250 }, profile, 4,
            batchWins.AsMemory(batch * 250, 250), headlineTurn, default, default)).ToArray();

        Assert.Equal(whole.Wins, (batches.Sum(p => p.Wins.Combo), batches.Sum(p => p.Wins.Combat),
            batches.Sum(p => p.Wins.CommanderDamage), batches.Sum(p => p.Wins.Drain)));
        Assert.Equal(whole.Losses, (batches.Sum(p => p.Losses.RivalWin), batches.Sum(p => p.Losses.LifeTotal)));
        for (int turn = 0; turn < whole.CumulativeWins.Count; turn++)
        {
            Assert.Equal(whole.CumulativeWins[turn], batches.Average(p => p.CumulativeWins[turn]), 12);
        }

        var fullWins = new bool[options.Games];
        var full = GoldfishSimulator.SimulatePairedSetting(deck, options, profile, 4, fullWins, headlineTurn, default, default);
        Assert.Equal(whole.WinRate, full.WinRate);
        Assert.Equal(fullWins, batchWins);
        Assert.Equal(whole.CumulativeWins[headlineTurn - 1], (double)batchWins.Count(won => won) / options.Games, 12);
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

    /// <summary>Checks that the paired outcome cutoff matches the solo curve and the overall pod win rate.</summary>
    [Fact]
    public void PairedOutcomeCutoff_MirrorsSoloCurveAndOverallPodRate()
    {
        var soloWins = new bool[4];
        var podWins = new bool[4];
        var solo = new GoldfishStatistics(soloWins, recordedWinByTurn: 6);
        var pod = new GoldfishStatistics(podWins);
        foreach (var statistics in new[] { solo, pod })
        {
            statistics.AddGame(GoldfishStatistics.Outcome.Combo, 0, [], null);
            statistics.AddGame(GoldfishStatistics.Outcome.Combat, 6, [], null);
            statistics.AddGame(GoldfishStatistics.Outcome.Combat, 7, [], null);
            statistics.AddGame(GoldfishStatistics.Outcome.RivalWin, 6, [], null);
        }

        Assert.Equal(new[] { false, true, false, false }, soloWins);
        Assert.Equal(new[] { true, true, true, false }, podWins);
        Assert.Equal(solo.CumulativeWins()[5], (double)soloWins.Count(won => won) / solo.Games);
        Assert.Equal((double)pod.Wins / pod.Games, (double)podWins.Count(won => won) / pod.Games);
    }

    /// <summary>Checks that card access includes the opening hand and ends at the selected turn.</summary>
    [Fact]
    public void SlotAccess_TracksTurnZeroAndStopsAtHeadline()
    {
        var deck = NoWinDeck();
        var slots = new byte[deck.Commanders.Count + deck.Library.Count];
        slots[deck.Commanders.Count] = 1;
        slots[deck.Commanders.Count + PodRules.HandSize] = 2;
        var access = new byte[1];
        var statistics = new GoldfishStatistics(recordedWinByTurn: 0, access: new(slots, access));
        var game = new GoldfishGame(deck, null, Seed, 0, statistics,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true });

        game.Play();

        Assert.Equal(1, access[0]);
        Assert.DoesNotContain(deck.Commanders.Count + PodRules.HandSize, game.Player!.Library.ToArray());
    }

    /// <summary>Checks that cards seen during a rejected opening hand still count toward access.</summary>
    [Fact]
    public void SlotAccess_IncludesCardsSeenInRejectedOpeningHand()
    {
        var deck = NoWinDeck();
        var shuffle = PodRules.Stream(Seed, 0, PodRules.DeckStream);
        int[] firstDeck = [.. Enumerable.Range(deck.Commanders.Count, deck.Library.Count).Reverse()];
        shuffle.Shuffle(firstDeck.AsSpan());
        int[] firstHand = firstDeck[^PodRules.HandSize..];
        var slots = new byte[deck.Commanders.Count + deck.Library.Count];
        for (int i = 0; i < firstHand.Length; i++)
        {
            slots[firstHand[i]] = (byte)(1 << i);
        }

        var access = new byte[1];
        var statistics = new GoldfishStatistics(recordedWinByTurn: 0, access: new(slots, access));
        var game = new GoldfishGame(deck, null, Seed, 0, statistics);
        var player = game.Player!;

        player.Open();

        Assert.True(player.MulliganBottomCount > 0);
        Assert.NotEmpty(firstHand.Except(player.Hand));
        Assert.Equal((byte)((1 << PodRules.HandSize) - 1), access[0]);
    }

    /// <summary>Checks that revealed and selected slots count without counting unseen cards that were only inspected internally.</summary>
    [Fact]
    public void SlotAccess_RecordsRevealedAndSelectedCardsInsteadOfLibraryInspections()
    {
        var expensive = Blank with { Name = "Expensive", ManaValue = 7 };
        var deck = DeckWithSlots([.. Enumerable.Repeat(Blank, PodRules.HandSize), expensive, Blank, Blank]);
        var slots = new byte[deck.Commanders.Count + deck.Library.Count];
        int firstHidden = deck.Commanders.Count + PodRules.HandSize;
        slots[firstHidden] = 1;
        slots[firstHidden + 1] = 2;
        slots[firstHidden + 2] = 4;
        var access = new byte[1];
        var statistics = new GoldfishStatistics(recordedWinByTurn: 0, access: new(slots, access));
        var game = new GoldfishGame(deck, null, Seed, 0, statistics,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true });
        var player = game.Player!;
        player.Open();

        Assert.Equal(firstHidden, player.TopCard);
        Assert.Equal(expensive, player.Card(player.TopCard));
        Assert.Contains(firstHidden + 2, player.Library.ToArray());
        Assert.Equal(0, access[0]);

        var creature = new GoldfishPlayer.Permanent(AttackerDeck().Library[0], 0, 0, false, false, 1);
        player.Explore(creature);
        Assert.Equal(1, access[0]);

        player.Discover(0);
        Assert.Equal(3, access[0]);

        player.SetAside(player.Library.IndexOf(firstHidden + 2));
        Assert.Equal(7, access[0]);
    }

    /// <summary>Checks that an unplayed top card counts only when the player has active permission to see it.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void SlotAccess_TopCardNotPlayed_RecordsOnlyWithActivePermission(bool permissionActive, bool topIsLand)
    {
        var permission = Spell("Play lands from the top", 0) with
        {
            IsPermanent = true,
            Effects = [new(EffectKind.LandsFromTop, Trigger.Continuous, 0)],
        };
        var handLand = new GoldfishCard
        {
            Name = "Red source",
            IsLand = true,
            HasLandFace = true,
            EntersUntapped = true,
            Types = CardType.Land,
            LandMana = new(ManaColor.Red, 1),
        };
        var top = topIsLand ? handLand with { Name = "Blue source", LandMana = new(ManaColor.Blue, 1) } : Blank;
        var deck = DeckWithSlots([permission, handLand, .. Enumerable.Repeat(Blank, PodRules.HandSize - 2), top]);
        int topId = deck.Commanders.Count + PodRules.HandSize;
        var slots = new byte[deck.Commanders.Count + deck.Library.Count];
        slots[topId] = 1;
        var access = new byte[1];
        var statistics = new GoldfishStatistics(recordedWinByTurn: 0, access: new(slots, access));
        var game = new GoldfishGame(deck, null, Seed, 0, statistics,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true });
        var player = game.Player!;
        player.Open();
        if (permissionActive)
        {
            int permissionId = deck.Commanders.Count;
            player.Hand.Remove(permissionId);
            player.Board.Add(new GoldfishPlayer.Permanent(permission, permissionId, 0, false, false, 0));
        }

        Assert.True(player.Policy.PlayLand());

        Assert.Contains(player.Board, permanent => permanent.Id == deck.Commanders.Count + 1 && permanent.Land);
        Assert.Equal(topId, player.TopCard);
        Assert.Equal(permissionActive ? (byte)1 : (byte)0, access[0]);
    }

    /// <summary>Checks that verified replacement metadata aligns duplicate slots and rejects unverified comparisons.</summary>
    [Fact]
    public void PreparedReplacementMetadata_MatchesDuplicateSlotsAndRejectsUnverifiedDecks()
    {
        var a = Blank with { Name = "A" };
        var b = Blank with { Name = "B" };
        var c = Blank with { Name = "C" };
        var before = DeckWithSlots(a, a, c);
        var after = DeckWithSlots(b, b, c);

        var declared = SwapVariant.ForPreparedReplacement("aligned", before, after, [("A", "B"), ("a", "b")]);

        Assert.Equal(new[] { 1, 2 }, declared.AccessSlotsAgainst(before));
        Assert.Null(declared.AccessSlotsAgainst(before with { }));
        Assert.Null((declared with { Deck = after with { } }).AccessSlotsAgainst(before));
        Assert.Null(SwapVariant.ForPreparedReplacement("missing", before, after, [("A", "B")]).AccessSlotsAgainst(before));
        var reordered = DeckWithSlots(c, b, b);
        Assert.Null(SwapVariant.ForPreparedReplacement("reordered", before, reordered, [("A", "B"), ("A", "B")])
            .AccessSlotsAgainst(before));
        var otherCommander = new GoldfishDeck([a], after.Library, []);
        Assert.Null(SwapVariant.ForPreparedReplacement("different commander", before, otherCommander, [("A", "B"), ("A", "B")])
            .AccessSlotsAgainst(before));
    }

    /// <summary>Checks that streamed access results reuse the baseline slot data and align by game.</summary>
    [Fact]
    public void AccessedOutcomes_SharesBaselineSlotBitsAndPairsByGame()
    {
        var a = Blank with { Name = "A" };
        var b = Blank with { Name = "B" };
        var c = Blank with { Name = "C" };
        var before = DeckWithSlots(a, a);
        var first = DeckWithSlots(b, a);
        var second = DeckWithSlots(c, c);
        SwapVariant[] variants =
        [
            SwapVariant.ForPreparedReplacement("first", before, first, [("A", "B")]),
            SwapVariant.ForPreparedReplacement("second", before, second, [("A", "C"), ("A", "C")]),
            new("undeclared", second),
        ];
        var capture = SwapAccessCatalog.Create(before, variants, games: 4)!;
        var baseline = capture.Batch(deck: 0, offset: 0, count: 2);
        baseline.Record(game: 0, id: 2);
        baseline.Record(game: 1, id: 1);
        capture.Batch(deck: 1, offset: 2, count: 2).Record(game: 0, id: 1);
        capture.Batch(deck: 2, offset: 2, count: 2).Record(game: 1, id: 0);
        bool[] beforeWins = [true, true, false, false];
        bool[] afterWins = [true, false, true, false];

        var firstEvidence = Measure(0);
        var secondEvidence = Measure(1);

        Assert.Equal(new PairedWinCounts(1, 1, 1, 1), firstEvidence.Counts);
        Assert.Equal(2, firstEvidence.AccessedEither);
        Assert.Equal(new PairedWinCounts(0, 1, 1, 0), firstEvidence.AccessedOutcomes);
        Assert.Equal(new PairedWinCounts(1, 1, 0, 0), secondEvidence.AccessedOutcomes);
        Assert.Null(Measure(2).AccessedOutcomes);

        // Runs the paired swap measurement using the deck or aligned-slot fixture and supplied variants.
        PairedWinEvidence Measure(int variant) => PairedWinEvidence.FromOutcomes(
            beforeWins, afterWins, comparisons: 3, provablyIdentical: false, capture.ForVariant(variant));
    }

    /// <summary>Checks that a verified replacement can report solo access even though normal-pace access was not measured.</summary>
    [Fact]
    public void Confirm_AlignedReplacement_ReportsSoloAccessWithoutNormalPaceAccess()
    {
        var before = NoWinDeck();
        var after = AttackerDeck();
        var aligned = SwapVariant.ForPreparedReplacement("attacker", before, after,
            [(before.Library[0].Name, after.Library[0].Name)]);

        var measured = SwapTester.Confirm(before, aligned, PodRules.TurnLimit, null, Bracket, Seed, 5, default);

        var headline = Assert.IsType<PairedWinEvidence>(measured.PairedHeadline);
        Assert.InRange(Assert.IsType<int>(headline.AccessedEither), 1, headline.Counts.Games - 1);
        Assert.Equal(headline.Counts.AfterOnly, headline.AccessedOutcomes!.Value.AfterOnly);
        Assert.Null(Assert.IsType<PairedWinEvidence>(measured.PairedNormalPace).AccessedEither);
    }

    /// <summary>Checks that identical deck lists produce no paired win-rate difference.</summary>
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
        var headline = Assert.IsType<PairedWinEvidence>(measurement.PairedHeadline);
        var normalPace = Assert.IsType<PairedWinEvidence>(measurement.PairedNormalPace);
        Assert.Equal(measurement.SoloBefore.CumulativeWins[result.HeadlineTurn - 1], headline.Counts.BothWin);
        Assert.Equal(new PairedWinInterval(0, 0), headline.Interval);
        Assert.Equal(new PairedWinInterval(0, 0), normalPace.Interval);
        Assert.Equal(0, headline.Counts.Discordant);
        Assert.Equal(0, normalPace.Counts.Discordant);
        Assert.Equal(default(PairedWinCounts), headline.AccessedOutcomes);
        Assert.Null(normalPace.AccessedOutcomes);
    }

    /// <summary>Checks that equal overall win totals can still contain improvements and regressions in individual pairs.</summary>
    [Fact]
    public void PairedCounts_EqualMarginals_PreserveBothDirectionsOfDiscordance()
    {
        var evidence = PairedWinEvidence.FromOutcomes([true, true, false, false],
            [true, false, true, false], comparisons: 1, provablyIdentical: false);

        Assert.Equal(new PairedWinCounts(1, 1, 1, 1), evidence.Counts);
        Assert.Equal(0, evidence.Counts.Difference);
        Assert.True(evidence.Interval.Lower < 0);
        Assert.True(evidence.Interval.Upper > 0);
    }

    /// <summary>Checks that distinct decks with zero observed wins still report uncertainty.</summary>
    [Fact]
    public void Run_DistinctDecksWithNoWins_RetainsUncertainty()
    {
        var result = Measure(NoWinDeck(), [new("distinct", NoWinDeck())]);
        var measurement = result.Confirmed["distinct"];

        Assert.All(new[] { measurement.PairedHeadline, measurement.PairedNormalPace }, paired =>
        {
            var evidence = Assert.IsType<PairedWinEvidence>(paired);
            Assert.Equal(new PairedWinCounts(0, 0, 0, measurement.SoloBefore.Games), evidence.Counts);
            Assert.True(evidence.Interval.Lower < 0);
            Assert.True(evidence.Interval.Upper > 0);
        });
    }

    /// <summary>Checks that renaming a functionally identical land preserves paired results.</summary>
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

    /// <summary>Checks that a rename which breaks an exact tutor target can produce a measured regression.</summary>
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

    /// <summary>Checks that rerunning the same deck comparison with the same seed reproduces the outcome.</summary>
    [Fact]
    public void SameSeedGivesSameResult()
    {
        var deck = NoWinDeck();
        SwapVariant[] variants = [new("attacker", AttackerDeck())];

        Assert.Equal(Snapshot(Measure(deck, variants)), Snapshot(Measure(deck, variants)));
    }

    /// <summary>Checks that the stronger comparison card produces a positive measured change.</summary>
    [Fact]
    public void BetterCardIsAGain()
    {
        var result = Measure(NoWinDeck(), [new("attacker", AttackerDeck())]);

        var measurement = result.Confirmed["attacker"];
        Assert.True(measurement.Headline.IsGain);
        Assert.True(measurement.CappedWinTurn.IsLoss);
        var paired = Assert.IsType<PairedWinEvidence>(measurement.PairedHeadline);
        Assert.Equal(measurement.SoloBefore.Games, paired.Counts.Games);
        Assert.Equal(measurement.SoloBefore.CumulativeWins[result.HeadlineTurn - 1], paired.Counts.BothWin + paired.Counts.BeforeOnly);
        Assert.Equal(measurement.SoloAfter.CumulativeWins[result.HeadlineTurn - 1], paired.Counts.BothWin + paired.Counts.AfterOnly);
        Assert.Equal(measurement.Headline.Mean, paired.Counts.Difference, 12);
    }

    /// <summary>Checks that contribution measures the outgoing and incoming card effects separately.</summary>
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

    /// <summary>Checks that functionally equivalent swap cards receive equal measured contributions.</summary>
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

    /// <summary>Checks that the neutral contribution baseline no longer completes the combo using the removed piece.</summary>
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

    /// <summary>Checks that uncertainty is calculated from paired batch differences.</summary>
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

    /// <summary>Checks selection of the curve turn nearest a half win share, using the earlier turn for a tie.</summary>
    [Fact]
    public void HeadlineTurnIsNearestHalfAndEarlierOnTies()
    {
        Assert.Equal(2, SwapTester.HeadlineTurn([0, 9, 11, 18], 20));
        Assert.Equal(3, SwapTester.HeadlineTurn([0, 5, 11, 18], 20));
        Assert.Equal(5, SwapTester.HeadlineTurn([0, 0, 0, 0, 0], 20));
        Assert.Equal(4, SwapTester.HeadlineTurn([0, 0, 0, 1, 1], 20));
    }

    /// <summary>Checks that normal-pace confirmation still runs when the baseline has no wins.</summary>
    [Fact]
    public void Run_NoBaselineWins_StillMeasuresNormalPaceConfirmation()
    {
        var deck = NoWinDeck();
        var variant = new SwapVariant("attacker", AttackerDeck(60));
        var result = Measure(deck, [variant]);

        Assert.Null(result.OpponentDelay);
        var measurement = result.Confirmed[variant.Id];
        var normal = Assert.Single(measurement.Opponents);
        Assert.Equal(0, normal.Delay);
        Assert.True(normal.WinRate.IsGain);
        var paired = Assert.IsType<PairedWinEvidence>(measurement.PairedNormalPace);
        Assert.Equal(measurement.SoloBefore.Games, paired.Counts.Games);
        Assert.Equal(0, paired.Counts.BothWin + paired.Counts.BeforeOnly);
        Assert.Equal(normal.WinRate.Mean, paired.Counts.Difference, 12);
    }

    /// <summary>Checks that screened comparisons report normal pace and separate delay sensitivities.</summary>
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

    /// <summary>Compares swap health metrics with those from an equivalent single-deck run.</summary>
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

    /// <summary>Checks that six screened variants retain only five places in confirmation.</summary>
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

    /// <summary>Verifies that maintaining interaction coverage helps a variant qualify for confirmation.</summary>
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

    /// <summary>Rejects an invalid starting game index.</summary>
    [Theory]
    [InlineData(-1, false)]
    [InlineData(1, true)]
    public void InvalidFirstGameIsRejected(int firstGame, bool learn)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            GoldfishSimulator.Run(NoWinDeck(), new() { Games = 100, FirstGame = firstGame, Learn = learn }));
    }

    /// <summary>Checks rule file ordering, line endings, names, and contents in the version fingerprint.</summary>
    [Fact]
    public void RuleFingerprintChangesOnlyWhenTheFilesChange()
    {
        (string File, string Text) first = ("A.json", "{\n  \"amount\": 1\n}\n");
        (string File, string Text) second = ("b.json", "[]\n");
        string original = GoldfishShippedRules.Fingerprint([first, second]);

        Assert.Equal(original, GoldfishShippedRules.Fingerprint([second, first]));
        Assert.Equal(original, GoldfishShippedRules.Fingerprint([
            (first.File, first.Text.Replace("\n", "\r\n", StringComparison.Ordinal)), second]));
        Assert.NotEqual(original, GoldfishShippedRules.Fingerprint([(first.File, first.Text.Replace('1', '2')), second]));
        Assert.NotEqual(original, GoldfishShippedRules.Fingerprint([first, second, ("c.json", "[]")]));
        Assert.NotEqual(original, GoldfishShippedRules.Fingerprint([first]));
        Assert.NotEqual(original, GoldfishShippedRules.Fingerprint([("Aa.json", first.Text), second]));
    }

    /// <summary>Checks the reproducible result pinned to this simulator version.</summary>
    [Fact]
    public void SimulatorVersion_PinnedResult()
    {
        const double expectedCurrentWinPercent = 41.48;
        const double expectedVariantWinPercent = 66.05;
        var result = SwapTester.Run(AttackerDeck(), [new("second attacker", AttackerDeck(2))], bracket: 4, seed: 1);
        var measurement = result.Confirmed["second attacker"];
        double currentWinPercent = 100 * measurement.SoloBefore.CumulativeWins[^1] / measurement.SoloBefore.Games;
        double variantWinPercent = 100 * measurement.SoloAfter.CumulativeWins[^1] / measurement.SoloAfter.Games;

        Assert.Matches(@"\Acommander-goldfish-3\+rules\.[0-9a-f]{8}\z", SwapTester.SimulatorVersion);
        Assert.True(currentWinPercent is > 0 and < 100, $"Current win percentage: {currentWinPercent:R}");
        Assert.True(variantWinPercent is > 0 and < 100, $"Variant win percentage: {variantWinPercent:R}");
        Assert.NotEqual(currentWinPercent, variantWinPercent);
        Assert.Equal(expectedCurrentWinPercent, currentWinPercent, precision: 10);
        Assert.Equal(expectedVariantWinPercent, variantWinPercent, precision: 10);
    }

    /// <summary>Runs the paired swap measurement using the deck or aligned-slot fixture and supplied variants.</summary>
    private static SwapTestResult Measure(GoldfishDeck deck, SwapVariant[] variants) =>
        SwapTester.Run(deck, variants, Bracket, Seed, 20, 5, default);

    /// <summary>Constructs a deck with explicit slot identities for aligned replacement tests.</summary>
    private static GoldfishDeck DeckWithSlots(params GoldfishCard[] slots) =>
        new([Blank], [.. slots, .. Enumerable.Repeat(Blank, 60 - slots.Length)], []);

    /// <summary>Builds a deck that cannot win the fixture race.</summary>
    private static GoldfishDeck NoWinDeck() => new([Blank], Enumerable.Repeat(Blank, 60).ToArray(), []);

    /// <summary>Creates a deck with the requested number of copies of its attacker.</summary>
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
