using System.Reflection;
using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishLearningTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Tests the evidence required before learned play changes a choice.</summary>
public sealed class GoldfishLearningGuardTests
{
    /// <summary>Checks that a positive estimate smaller than its error cannot change play.</summary>
    [Fact]
    public void ChooseRequiresGainAboveStandardError()
    {
        var fit = new GoldfishLearnFit([0d, 1d], new double[,] { { 0, 0 }, { 0, 4 } }, [50, 50]);

        Assert.Equal(1, fit.Choose([(1, default), (2, new(1))], 1));
    }

    /// <summary>Checks that choosing keeps the largest gain that clears its contrast error.</summary>
    [Fact]
    public void ChooseUsesLargestGainAboveItsContrastError()
    {
        var covariance = new double[4, 4];
        covariance[1, 1] = 25;
        var fit = new GoldfishLearnFit([0d, -4d, 3d, 2d], covariance, [50, 50, 50, 50]);

        // Why: Shared term 1 cancels for gains of 3 and 2. Dropping it gains 4 but has error sqrt(25).
        Assert.Equal(2, fit.Choose([(1, new(1)), (2, new(2, 1)), (3, new(3, 1)), (4, default)], 1));
    }

    /// <summary>Checks the practice boundary on both sides of a choice.</summary>
    [Theory]
    [InlineData(49, 50, 1)]
    [InlineData(50, 49, 1)]
    [InlineData(50, 50, 2)]
    public void ChooseRequiresFiftySamplesForBothChoices(int currentSupport, int alternativeSupport, int expected)
    {
        var fit = new GoldfishLearnFit([0d, 1d], new double[2, 2], [currentSupport, alternativeSupport]);

        Assert.Equal(expected, fit.Choose([(1, default), (2, new(1))], 1));
    }

    /// <summary>Checks the direction and three-standard-error threshold for helpful cards.</summary>
    [Theory]
    [InlineData(-4, false)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public void HelpfulRequiresPositiveCastGainAboveThreeStandardErrors(double gain, bool listed)
    {
        Assert.Equal(listed, HelpfulCards(gain, 50, 50, variance: 1).Contains("Spell"));
    }

    /// <summary>Checks the practice boundary for both casting and holding.</summary>
    [Theory]
    [InlineData(49, 50, false)]
    [InlineData(50, 49, false)]
    [InlineData(50, 50, true)]
    public void HelpfulRequiresFiftyPracticeSamplesForCastAndHold(int castSupport, int holdSupport, bool listed)
    {
        Assert.Equal(listed, HelpfulCards(4, castSupport, holdSupport, variance: 0).Contains("Spell"));
    }

    /// <summary>Checks which observed cards are helpful and how they are displayed.</summary>
    [Fact]
    public void HelpfulSkipsUnsupportedCardsAndRanksLabeledCastGains()
    {
        var features = new GoldfishLearnFeatures(["Unsupported", "Smaller", "BelowHold", "Larger"]);
        var hold = new GoldfishOption(GoldfishOption.HoldId, "hold", 2);
        var unsupported = new GoldfishOption(1, "Unsupported", 2);
        var smaller = new GoldfishOption(2, "Smaller", 2);
        var belowHold = new GoldfishOption(3, "BelowHold", 2);
        var larger = new GoldfishOption(4, "Larger", 2);
        var decision = CastDecision(1, hold, [hold, smaller, belowHold, larger]);
        var observations = new GoldfishLearnObservations(features);
        observations.Observe(CastDecision(1, hold, [hold, unsupported]), default);
        observations.Observe(decision, default);

        var values = new double[features.Size];
        var covariance = new double[features.Size, features.Size];
        var support = Enumerable.Repeat(50, features.Size).ToArray();
        var unsupportedTerms = features.Terms(decision, unsupported);
        var holdTerms = features.Terms(decision, hold);
        int smallerIndex = features.Terms(decision, smaller).First;
        support[GoldfishLearnFeatures.SupportIndex(unsupportedTerms)] = 0;
        values[holdTerms.First] = 6;
        values[smallerIndex] = 10;
        values[features.Terms(decision, belowHold).First] = 5;
        values[features.Terms(decision, larger).First] = 13;
        covariance[holdTerms.First, holdTerms.First] = 1;
        covariance[smallerIndex, smallerIndex] = 4;
        covariance[holdTerms.First, smallerIndex] = covariance[smallerIndex, holdTerms.First] = 2;
        var fit = new GoldfishLearnFit(values, covariance, support);

        // Why: Cast minus hold gives 7, 4, and -1. The smaller gain clears 3 * sqrt(4 + 1 - 2 * 2).
        var helpful = observations.Helpful(fit, name => name + " (simplified)", default);

        Assert.Equal(new[] { "Larger (simplified)", "Smaller (simplified)" },
            helpful[GoldfishLearnObservations.ThreatName(decision.Threat)]);
    }

    /// <summary>Checks that repeated opportunities retain their weight across merges.</summary>
    [Fact]
    public void HelpfulWeightsRepeatedOpportunitiesAcrossMerges()
    {
        var features = new GoldfishLearnFeatures(["Spell"]);
        var hold = new GoldfishOption(GoldfishOption.HoldId, "hold", 2);
        var cast = new GoldfishOption(1, "Spell", 2);
        var early = CastDecision(1, hold, [hold, cast]);
        var late = CastDecision(4, hold, [hold, cast]);
        var observations = new GoldfishLearnObservations(features);
        observations.Observe(early, default);
        observations.Observe(early, default);
        var other = new GoldfishLearnObservations(features);
        other.Observe(early, default);
        other.Observe(late, default);
        observations.Merge(other, default);

        var values = new double[features.Size];
        values[features.Terms(early, cast).First] = 2;
        values[features.Terms(late, cast).First] = -4;
        var fit = new GoldfishLearnFit(values, new double[features.Size, features.Size],
            Enumerable.Repeat(50, features.Size).ToArray());

        // Why: The mean gain is (3 * 2 - 4) / 4 = 0.5. Two or fewer early observations put it at or below zero.
        var helpful = observations.Helpful(fit, name => name, default);

        Assert.Equal(new[] { "Spell" }, helpful[GoldfishLearnObservations.ThreatName(early.Threat)]);
    }

    /// <summary>Checks that fitting and the covariance solve honor cancellation.</summary>
    [Fact]
    public void FitAndCovarianceSolveHonorCancellation()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var fitError = Assert.Throws<OperationCanceledException>(() =>
        {
            GoldfishLearnFit.Fit([], 2, 1, 1, source.Token);
        });
        Assert.Equal(source.Token, fitError.CancellationToken);

        var solve = typeof(GoldfishLearnFit).GetMethod("SolveColumns", BindingFlags.Static | BindingFlags.NonPublic)!;
        var error = Assert.Throws<TargetInvocationException>(() =>
        {
            solve.Invoke(null, new object[] { new double[,] { { 1 } }, new double[1, 1], false, 1, source.Token });
        });
        Assert.Equal(source.Token, Assert.IsType<OperationCanceledException>(error.InnerException).CancellationToken);
    }

    /// <summary>Checks that each practice sample contributes once per support index.</summary>
    [Fact]
    public void FitCountsSamplesOncePerSharedSupportIndex()
    {
        GoldfishLearnTerms current = new(1);
        GoldfishLearnTerms alternative = new(2);
        var samples = Enumerable.Repeat(new GoldfishLearnSample(current, alternative, 2, 0), 50).ToArray();

        // Why: Both terms use the hold support index, so 49 samples contribute 49 despite their weight of 2.
        var belowMinimum = GoldfishLearnFit.Fit(samples.AsSpan(0, 49), 3, 1, 1, default);
        var atMinimum = GoldfishLearnFit.Fit(samples, 3, 1, 1, default);

        Assert.False(belowMinimum.IsSupported(current));
        Assert.True(atMinimum.IsSupported(current));
    }

    /// <summary>Checks that covariance squares the weighted residual.</summary>
    [Fact]
    public void FitCovarianceSquaresWeightedResiduals()
    {
        GoldfishLearnSample[] samples = [new(new(1), new(2), 1, 0), new(new(1), new(2), 2, 7)];

        var fit = GoldfishLearnFit.Fit(samples, 3, 1, 1, default);

        // Why: The ridge denominator along the contrast is 1 + 2 * (1 + 2) = 7.
        // The fitted difference is 2 * (1 * 0 + 2 * 7) / 7 = 4.
        Assert.Equal((4.0 * 4 + 6.0 * 6) / (7 * 7), fit.Covariance[1, 1], precision: 10);
    }

    /// <summary>Checks covariance when the two solve directions produce different results.</summary>
    [Fact]
    public void FitSolvesCovarianceOnBothAxes()
    {
        GoldfishLearnSample[] samples = [new(default, new(1), 1, 1), new(new(2), new(1), 1, 0)];

        var fit = GoldfishLearnFit.Fit(samples, 3, 1, 1, default);

        // Why: The inverse normal matrix has first row (2, 1) / 5. The residuals are 3/5 and -1/5,
        // so the first-feature variance is (2/5 * 3/5)^2 + ((2/5 - 1/5) * -1/5)^2.
        Assert.Equal(37.0 / 625, fit.Covariance[1, 1], precision: 10);
    }

    /// <summary>Checks that an observed gain still has to clear the choosing threshold.</summary>
    [Fact]
    public void ChoosingRejectsPositiveGainWithInsufficientEvidence()
    {
        var deck = ToyDeck();
        const int first = 2_000_000;
        foreach (int seed in new[] { 17, 29, 71, 101 })
        {
            var options = new GoldfishOptions { Seed = seed };
            var learning = new GoldfishLearning(deck, options, Settings);
            var games = Games(deck, options, 3);
            var samples = Practice(learning, games, [], 0, false, Settings.PracticeSamples);
            var fit = GoldfishLearnFit.Fit(samples, Features(deck).Size, 1, 1, default);
            int gain = 0;
            int changed = 0;
            for (int count = 1; count <= 64; count++)
            {
                var single = Compare(learning, games, [], [fit], first + count - 1, 1);
                int difference = (int)(single.WinRate.Learned!.Value - single.WinRate.Today!.Value);
                gain += difference;
                changed += Math.Abs(difference);
                if (count >= 2 && gain == 1 && 1d / count <= Math.Sqrt((changed - 1d / count) / (count - 1) / count))
                {
                    var screened = new GoldfishLearning(deck, options, Settings with { ChoosingGames = count });
                    List<GoldfishLearnFit> kept = [];
                    Train(screened, games, speed: false, kept);
                    Assert.Empty(kept);
                    return;
                }
            }
        }

        Assert.Fail("Expected a choosing window with a one-win gain and an error at least as large.");
    }

    /// <summary>Checks the reported result against games in the fresh comparison window.</summary>
    [Fact]
    public void FinalComparisonPlaysFreshGames()
    {
        var deck = ToyDeck();
        var options = new GoldfishOptions { Seed = 17 };
        var settings = Settings with { ComparisonGames = 64 };
        var learning = new GoldfishLearning(deck, options, settings);
        List<GoldfishLearnFit> kept = [];
        var report = learning.Run(3, default, kept);
        Assert.NotEmpty(kept);

        var games = Games(deck, options, 3);
        var fresh = Compare(learning, games, [], kept, 3_000_000, settings.ComparisonGames);
        var choosing = Compare(learning, games, [], kept, 2_000_000, settings.ComparisonGames);
        Assert.NotEqual(choosing, fresh);
        Assert.Equal(fresh, report.Comparison);
    }

    /// <summary>Checks that a second practice batch plays the next games.</summary>
    [Fact]
    public void LaterPracticeBatchPlaysFreshGames()
    {
        const int batchSize = 4096;
        const int nextCount = 32;
        const int count = batchSize + nextCount;
        var deck = ToyDeck(cost: 1);
        var options = new GoldfishOptions { Seed = 17 };
        var settings = Settings with { PracticeGames = count, PracticeSamples = count };
        var learning = new GoldfishLearning(deck, options, settings);
        var features = Features(deck);
        int first = GoldfishLearning.PracticeStart(0);

        var expected = Observe(first + batchSize).ToArray();
        Assert.False(expected.SequenceEqual(Observe(first)));

        var samples = Practice(learning, Games(deck, options, null), [], 0, true, count);
        Assert.Equal(count, samples.Length);
        Assert.Equal(expected, samples.Skip(batchSize).Select(sample => (sample.Current, sample.Alternative, sample.Weight)));

        // Record the decision observations used to compare the trial policy.
        IEnumerable<(GoldfishLearnTerms Current, GoldfishLearnTerms Alternative, int Weight)> Observe(int start)
        {
            for (int game = start; game < start + nextCount; game++)
            {
                var recorder = new GoldfishRecorder(PodRules.Stream(options.Seed, game, PodRules.ChoiceStream));
                new GoldfishGame(deck, null, options.Seed, game, null, chooser: recorder).Play();
                var decision = Assert.IsType<GoldfishDecision>(recorder.Sample);
                var current = decision.Options.Single(option => option.Id == decision.DefaultId);
                var alternative = recorder.PickAlternative(decision);
                yield return (features.Terms(decision, current), features.Terms(decision, alternative), recorder.Decisions);
            }
        }
    }

    /// <summary>Checks that later rounds record choices under the policy already kept.</summary>
    [Fact]
    public void LaterPracticeUsesKeptPolicy()
    {
        var deck = ToyDeck();
        var options = new GoldfishOptions { Seed = 17 };
        const int count = 64;
        var learning = new GoldfishLearning(deck, options, Settings with { PracticeGames = count });
        var games = Games(deck, options, null);
        var features = Features(deck);
        var fit = PreferWinningSpell(features);
        var expected = new List<(GoldfishLearnTerms Current, GoldfishLearnTerms Alternative, int Weight)>();
        for (int number = 20_000_000; number < 20_000_000 + count; number++)
        {
            var recorder = new GoldfishRecorder(PodRules.Stream(options.Seed, number, PodRules.ChoiceStream),
                decision => fit.Choose(features.OptionTerms(decision), decision.DefaultId));
            new GoldfishGame(deck, null, options.Seed, number, null, chooser: recorder).Play();
            if (recorder.Sample is { } decision)
            {
                var current = decision.Options.Single(option => option.Id == decision.DefaultId);
                var alternative = recorder.PickAlternative(decision);
                expected.Add((features.Terms(decision, current), features.Terms(decision, alternative), recorder.Decisions));
            }
        }

        var unchanged = Practice(learning, games, [], 1, true, count);
        var learned = Practice(learning, games, [fit], 1, true, count);
        Assert.False(expected.SequenceEqual(unchanged.Select(sample => (sample.Current, sample.Alternative, sample.Weight))));
        Assert.Equal(expected, learned.Select(sample => (sample.Current, sample.Alternative, sample.Weight)));
    }

    /// <summary>Checks that a later table can keep an earlier table's choice.</summary>
    [Fact]
    public void LaterTableKeepsEarlierChoiceWhenGainsTie()
    {
        var deck = ToyDeck();
        var learning = new GoldfishLearning(deck, new GoldfishOptions(), Settings);
        var features = Features(deck);
        var first = PreferWinningSpell(features);
        var second = new GoldfishLearnFit(new double[features.Size], new double[features.Size, features.Size],
            Enumerable.Repeat(50, features.Size).ToArray());
        var hold = new GoldfishOption(GoldfishOption.HoldId, "hold", 0);
        var win = new GoldfishOption(1, "Win", 0);
        var decision = CastDecision(1, hold, [hold, win]);
        var choose = typeof(GoldfishLearning).GetMethod("Choose", InstanceMembers)!;

        // Why: The first table gains 1 by casting Win. The second sees zero gain and should keep that choice.
        Assert.Equal(win.Id, Assert.IsType<int>(choose.Invoke(learning,
            [new GoldfishLearnFit[] { first, second }, decision, CancellationToken.None])));
    }

    /// <summary>Checks that a candidate must improve on the previously kept policy.</summary>
    [Fact]
    public void CandidateMustImproveOnPreviousPolicy()
    {
        var deck = ToyDeck();
        var options = new GoldfishOptions { Seed = 17 };
        var settings = Settings with { PracticeGames = 1, PracticeSamples = 1, ChoosingGames = 64 };
        var learning = new GoldfishLearning(deck, options, settings);
        var games = Games(deck, options, null);
        var fit = PreferWinningSpell(Features(deck));
        List<GoldfishLearnFit> kept = [fit];
        var improved = Compare(learning, games, [], kept, 2_000_000, settings.ChoosingGames);
        Assert.True(improved.MeanWinTurn.High < 0);

        Assert.Single(Practice(learning, games, [fit], 0, true, 1));
        Train(learning, games, speed: true, kept);

        Assert.Same(fit, Assert.Single(kept));
    }

    /// <summary>Checks that a win rate between two and twenty percent uses wins.</summary>
    [Fact]
    public void LowButSufficientWinRateDoesNotFallBackToSpeed()
    {
        foreach (int cost in new[] { 6, 7, 8 })
        {
            var deck = ToyDeck(cost);
            var options = new GoldfishOptions { Seed = 17 };
            var settings = new GoldfishLearnSettings(50, 1, 1, 2, 2) { Workers = 1 };
            var learning = new GoldfishLearning(deck, options, settings);
            for (int bracket = 3; bracket <= 5; bracket++)
            {
                var tally = Compare(learning, Games(deck, options, bracket), [], [], 1_000_000, 50);
                if (tally.WinRate.Today is >= 0.02 and < 0.20)
                {
                    Assert.Equal("Wins at this bracket", learning.Run(bracket, default, keptTables: []).Score);
                    return;
                }
            }
        }

        Assert.Fail("Expected a fixture with one to nine wins in 50 screening games.");
    }

    private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>Builds the reproducible game set for learning guard tests.</summary>
    private static object Games(GoldfishDeck deck, GoldfishOptions options, int? bracket)
    {
        var type = typeof(GoldfishLearning).GetNestedType("Games", BindingFlags.NonPublic)!;
        return type.GetConstructors(InstanceMembers).Single().Invoke(
            [deck, options, bracket is int value ? PodProfile.ForBracket(value) : null]);
    }

    /// <summary>Runs the learning policy's practice games for the supplied fixture.</summary>
    private static GoldfishLearnSample[] Practice(GoldfishLearning learning, object games,
        GoldfishLearnFit[] tables, int round, bool speed, int count)
    {
        var samples = new GoldfishLearnSample[count];
        var method = typeof(GoldfishLearning).GetMethod("Practice", InstanceMembers)!;
        int usable = Assert.IsType<int>(method.Invoke(learning, [games, tables, round, speed, samples, CancellationToken.None]));
        return samples[..usable];
    }

    /// <summary>Compares the candidate and baseline policies against matched game seeds.</summary>
    private static GoldfishLearnComparison Compare(GoldfishLearning learning, object games,
        IReadOnlyList<GoldfishLearnFit> current, IReadOnlyList<GoldfishLearnFit> candidate, int first, int count)
    {
        var method = typeof(GoldfishLearning).GetMethod("Pair", InstanceMembers)!;
        var tally = method.Invoke(learning, [games, current, candidate, first, count, false, false, false, CancellationToken.None])!;
        return Assert.IsType<GoldfishLearnComparison>(tally.GetType().GetProperty("Comparison", InstanceMembers)!.GetValue(tally));
    }

    /// <summary>Trains the policy with the supplied practice configuration.</summary>
    private static void Train(GoldfishLearning learning, object games, bool speed, List<GoldfishLearnFit> kept)
    {
        var method = typeof(GoldfishLearning).GetMethod("Train", InstanceMembers)!;
        method.Invoke(learning, [games, speed, kept, null, CancellationToken.None]);
    }

    /// <summary>Builds the decision features used to score the test options.</summary>
    private static GoldfishLearnFeatures Features(GoldfishDeck deck) =>
        new(deck.Commanders.Concat(deck.Library).Select(card => card.Name));

    /// <summary>Selects the winning spell when the fixture decision offers it.</summary>
    private static GoldfishLearnFit PreferWinningSpell(GoldfishLearnFeatures features)
    {
        var values = new double[features.Size];
        var option = new GoldfishOption(1, "Win", 0);
        foreach (int turn in new[] { 1, 4, 7, 10 })
        {
            var decision = new GoldfishDecision(1, GoldfishDecisionKind.Cast, turn, GoldfishCastingPass.Main,
                option.Id, [option], GoldfishThreat.Normal);
            values[features.Terms(decision, option).First] = 1;
        }

        return new(values, new double[features.Size, features.Size], Enumerable.Repeat(50, features.Size).ToArray());
    }

    /// <summary>Constructs a cast decision for the named fixture options.</summary>
    private static GoldfishDecision CastDecision(int turn, GoldfishOption hold, GoldfishOption[] options) =>
        new(1, GoldfishDecisionKind.Cast, turn, GoldfishCastingPass.Main, hold.Id, options, GoldfishThreat.Normal);

    /// <summary>Extracts the cards reported as helpful during the learning run.</summary>
    private static string[] HelpfulCards(double gain, int castSupport, int holdSupport, double variance)
    {
        var features = new GoldfishLearnFeatures(["Spell"]);
        var hold = new GoldfishOption(GoldfishOption.HoldId, "hold", 2);
        var cast = new GoldfishOption(1, "Spell", 2);
        var decision = CastDecision(1, hold, [hold, cast]);
        var castTerms = features.Terms(decision, cast);
        var holdTerms = features.Terms(decision, hold);
        var values = new double[features.Size];
        var covariance = new double[features.Size, features.Size];
        var support = new int[features.Size];
        values[castTerms.First] = gain;
        covariance[castTerms.First, castTerms.First] = variance;
        support[GoldfishLearnFeatures.SupportIndex(castTerms)] = castSupport;
        support[GoldfishLearnFeatures.SupportIndex(holdTerms)] = holdSupport;
        var fit = new GoldfishLearnFit(values, covariance, support);
        var observations = new GoldfishLearnObservations(features);
        observations.Observe(decision, default);

        return observations.Helpful(fit, name => name, default)[GoldfishLearnObservations.ThreatName(decision.Threat)];
    }
}
