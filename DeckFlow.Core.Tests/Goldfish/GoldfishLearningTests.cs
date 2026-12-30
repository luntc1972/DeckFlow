using System.Text.Json;
using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Tests the weighted fit and the one-deck learning workflow.</summary>
public sealed class GoldfishLearningTests
{
    internal static GoldfishLearnSettings Settings => new(300, 1600, 1600, 512, 768) { Workers = 1 };

    /// <summary>Checks known coefficients, shrinking errors and the practice requirement.</summary>
    [Fact]
    public void FitRecoversValuesAndRequiresPracticeForBothChoices()
    {
        var features = new GoldfishLearnFeatures(["Practiced", "Unseen"]);
        var hold = new GoldfishOption(-1, "hold", 2);
        var practiced = new GoldfishOption(1, "Practiced", 3);
        var unseen = new GoldfishOption(2, "Unseen", 3);
        var decision = new GoldfishDecision(1, GoldfishDecisionKind.Cast, 1, GoldfishCastingPass.Main,
            -1, [hold, practiced, unseen], GoldfishThreat.Normal);
        var before = features.Terms(decision, hold);
        var after = features.Terms(decision, practiced);
        var data = Enumerable.Range(0, 1000)
            .Select(i => new GoldfishLearnSample(before, after, 1, i % 4 == 0 ? 0 : 1)).ToArray();
        var small = GoldfishLearnFit.Fit(data.AsSpan(0, 100), features.Size, 1, 1, default);
        var large = GoldfishLearnFit.Fit(data, features.Size, 1, 1, default);

        Assert.Equal(3750d / 5001, after.Value(large.Values) - before.Value(large.Values), 10);
        Assert.InRange(large.Error(before, after), .01, .02);
        Assert.True(large.Error(before, after) < small.Error(before, after));
        Assert.Equal(1, large.Choose(features.OptionTerms(decision), -1));
        Assert.True(features.Terms(decision, unseen).Value(large.Values) > 0);
        Assert.Equal(-1, large.Choose(features.OptionTerms(decision with { Options = [hold, unseen] }), -1));
        Assert.Equal(2, large.Choose(features.OptionTerms(decision), 2));
    }

    /// <summary>Checks the recorded hand row for a paid mulligan and the zero point.</summary>
    [Fact]
    public void OpeningHandUsesLandsCheapManaAndCardsKept()
    {
        var features = new GoldfishLearnFeatures([]);
        var keep = new GoldfishOption(0, "keep");
        var mulligan = new GoldfishOption(1, "mulligan");
        var decision = new GoldfishDecision(1, GoldfishDecisionKind.OpeningHand, 0, GoldfishCastingPass.None,
            0, [keep, mulligan], GoldfishThreat.Normal, new(3, 1, 7));
        var paid = decision with { OpeningHand = new(3, 1, 6) };
        Assert.Equal(default(GoldfishLearnTerms), features.Terms(paid, mulligan));
        Assert.Equal(features.Terms(decision, keep).First + 1, features.Terms(paid, keep).First);
        Assert.Equal(features.Terms(paid, keep).First + 2,
            features.Terms(paid with { OpeningHand = new(3, 2, 6) }, keep).First);

        var mana = Spell("Cheap mana", 2) with { PermanentMana = new Mana(ManaColor.White, 1) };
        var recorder = new OpeningRecorder();
        var script = new GoldfishScript { KeepDeckOrder = true };
        GoldfishCard[] opening = [Land, Land, Land, mana, mana, Blank, Blank];
        var deck = Deck([Blank], opening.Concat(opening).Concat(opening).ToArray());
        var game = new GoldfishGame(deck, null, 1, 0, null, script, chooser: recorder);
        game.Play();
        Assert.Equal([7, 7, 6], recorder.Hands.Select(hand => hand.CardsKept).ToArray());
        Assert.All(recorder.Hands, hand => Assert.Equal(new GoldfishOpeningHand(3, 2, hand.CardsKept), hand));
    }

    /// <summary>Checks that both tables and reports agree across worker counts.</summary>
    [Fact]
    public void WorkerCountsProduceIdenticalTablesAndReports()
    {
        var deck = ToyDeck();
        var options = new GoldfishOptions { Seed = 17 };
        List<GoldfishLearnFit> expected = [];
        var report = new GoldfishLearning(deck, options, Settings).Run(3, default, expected);
        Assert.NotEmpty(expected);
        foreach (int workers in new[] { 4, 8 })
        {
            List<GoldfishLearnFit> actual = [];
            var parallel = new GoldfishLearning(deck, options, Settings with { Workers = workers }).Run(3, default, actual);
            Assert.Equal(JsonSerializer.Serialize(report), JsonSerializer.Serialize(parallel));
            Assert.Equal(expected.Count, actual.Count);
            for (int round = 0; round < expected.Count; round++)
            {
                Assert.Equal(expected[round].Values, actual[round].Values);
                Assert.Equal(expected[round].Covariance.Cast<double>(), actual[round].Covariance.Cast<double>());
            }
        }
    }

    /// <summary>Checks that casting the winning spell before the commander wins more fresh games.</summary>
    [Fact]
    public void LearnsToCastTheWinningSpell()
    {
        var report = new GoldfishLearning(ToyDeck(), new() { Seed = 17 }, Settings).Run(3, default);
        Assert.Equal("Wins at this bracket", report.Score);
        Assert.InRange(report.RoundsKept, 1, 3);
        Assert.True(report.Comparison.WinRate.Low > 0);
        Assert.Contains(report.FrequentChanges!, change => change.From == "Decoy" && change.To == "Win");
        Assert.NotNull(report.SoloComparison);
    }

    /// <summary>Checks that weighting removes a spurious benefit caused by short losses.</summary>
    [Fact]
    public void DecisionCountsRemoveShortGameBias()
    {
        var keep = new GoldfishLearnTerms(1);
        var shortWins = Enumerable.Repeat(new GoldfishLearnSample(default, keep, 1, 1), 800);
        var longLosses = Enumerable.Repeat(new GoldfishLearnSample(default, keep, 8, -1), 100);
        var samples = shortWins.Concat(longLosses).ToArray();
        var weighted = GoldfishLearnFit.Fit(samples, 2, 1, 1, default);
        var unweighted = GoldfishLearnFit.Fit(samples.Select(sample => sample with { Weight = 1 }).ToArray(), 2, 1, 1, default);
        Assert.Equal(0, weighted.Values[1]);
        Assert.True(weighted.Error(default, keep) > 0);
        Assert.True(unweighted.Values[1] > unweighted.Error(default, keep));
    }

    /// <summary>Checks that randomized practice signs do not show a real gain on fresh games.</summary>
    [Fact]
    public void RandomizedOutcomeSignsDoNotShowFreshGains()
    {
        var report = new GoldfishLearning(ToyDeck(), new() { Seed = 17 }, Settings)
            .Run(3, default, controlSigns: new Random(71));
        Assert.True(report.Comparison.WinRate.Low <= 0);
    }

    /// <summary>Checks the low-win fallback, sample cap and unchanged policy.</summary>
    [Fact]
    public void ScreeningBelowTwoPercentUsesSoloSpeedAndKeepsTodaysPlay()
    {
        var settings = new GoldfishLearnSettings(40, 100, 23, 30, 40) { Workers = 1 };
        var report = new GoldfishLearning(Deck([Blank], []), new(), settings).Run(3, default);
        Assert.Equal("Speed without rivals", report.Score);
        Assert.Equal(23, Assert.Single(report.UsableSamples));
        Assert.Equal(0, report.RoundsKept);
        Assert.Equal(new GoldfishLearnMetric(0, 0, 0, 0, 0), report.Comparison.WinRate);
        Assert.Equal(new GoldfishLearnMetric(null, null, null, null, null), report.Comparison.MeanWinTurn);
        Assert.Equal("Today's play was kept.", report.Summary);
        Assert.Null(report.HelpfulCards);
        Assert.Null(report.FrequentChanges);
    }

    /// <summary>Checks that shared speed training produces the same reports as separate runs.</summary>
    [Fact]
    public void SpeedBracketsMatchSeparateReports()
    {
        var deck = Deck([Blank], []);
        int[] brackets = [4, 5];
        var options = new GoldfishOptions
        {
            Games = GoldfishOptions.MinimumGames,
            Brackets = brackets,
            Learn = true,
            LearnSettings = new(40, 100, 23, 30, 40) { Workers = 1 },
        };

        var combined = GoldfishSimulator.Run(deck, options).LearnedPlay!;
        Assert.Equal(brackets, combined.Select(report => report.Bracket));
        for (int i = 0; i < brackets.Length; i++)
        {
            var separate = Assert.Single(GoldfishSimulator.Run(deck, options with { Brackets = [brackets[i]] }).LearnedPlay!);
            Assert.Equal("Speed without rivals", combined[i].Score);
            Assert.Equal(23, Assert.Single(combined[i].UsableSamples));
            Assert.Equal(JsonSerializer.Serialize(separate), JsonSerializer.Serialize(combined[i]));
        }
    }

    /// <summary>Checks the reserved game ranges, including all practice attempts.</summary>
    [Fact]
    public void PracticeChoosingAndComparisonUseDisjointGameNumbers()
    {
        var settings = new GoldfishLearnSettings();
        (int Start, int Count)[] ranges =
        [
            (0, GoldfishOptions.MaximumGames),
            (GoldfishLearning.ScreeningStart, settings.ScreeningGames),
            (GoldfishLearning.ChoosingStart, settings.ChoosingGames),
            (GoldfishLearning.ComparisonStart, settings.ComparisonGames),
            .. Enumerable.Range(0, GoldfishLearning.RoundLimit)
                .Select(round => (GoldfishLearning.PracticeStart(round), settings.PracticeGames)),
        ];
        Assert.Equal([0, 1_000_000, 2_000_000, 3_000_000, 10_000_000, 20_000_000, 30_000_000],
            ranges.Select(range => range.Start).ToArray());
        for (int i = 1; i < ranges.Length; i++)
        {
            Assert.True(ranges[i - 1].Start + ranges[i - 1].Count <= ranges[i].Start);
        }
    }

    /// <summary>Practice records decisions using its own stream for the same shuffled games.</summary>
    [Fact]
    public void PracticeUsesChoiceStreamInsteadOfShuffleStream()
    {
        const int count = 32;
        var deck = ToyDeck();
        var options = new GoldfishOptions { Seed = 17 };
        var settings = Settings with { PracticeGames = count, PracticeSamples = count };
        var learning = new GoldfishLearning(deck, options, settings);
        var samples = new GoldfishLearnSample[count];
        var features = new GoldfishLearnFeatures(deck.Commanders.Concat(deck.Library).Select(card => card.Name));

        // Why: Inspect the real practice samples before fitting can hide a change in their random stream.
        const System.Reflection.BindingFlags members =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var gamesType = typeof(GoldfishLearning).GetNestedType("Games", System.Reflection.BindingFlags.NonPublic)!;
        var games = gamesType.GetConstructors(members).Single().Invoke([deck, options, null]);
        var practice = typeof(GoldfishLearning).GetMethod("Practice", members)!;
        int usable = Assert.IsType<int>(practice.Invoke(learning,
            [games, Array.Empty<GoldfishLearnFit>(), 0, true, samples, CancellationToken.None]));

        var actual = samples.Take(usable).Select(sample => (sample.Current, sample.Alternative, sample.Weight)).ToArray();
        Assert.NotEmpty(actual);
        Assert.Equal(RecordChoices(6), actual);
        Assert.False(RecordChoices(0).SequenceEqual(actual));

        // Collects the policy's observed choices for the controlled game.
        (GoldfishLearnTerms Current, GoldfishLearnTerms Alternative, int Weight)[] RecordChoices(int stream)
        {
            var choices = new List<(GoldfishLearnTerms, GoldfishLearnTerms, int)>();
            int start = GoldfishLearning.PracticeStart(0);
            for (int number = start; number < start + count; number++)
            {
                var recorder = new GoldfishRecorder(PodRules.Stream(options.Seed, number, stream));
                new GoldfishGame(deck, null, options.Seed, number, null, chooser: recorder).Play();
                if (recorder.Sample is { } decision)
                {
                    var current = decision.Options.Single(option => option.Id == decision.DefaultId);
                    var alternative = recorder.PickAlternative(decision);
                    choices.Add((features.Terms(decision, current), features.Terms(decision, alternative), recorder.Decisions));
                }
            }

            return choices.ToArray();
        }
    }

    /// <summary>Checks that wins-trained and speed-trained brackets can run in either order.</summary>
    [Fact]
    public void WinningBracketMatchesSeparateInstancesInBothOrders()
    {
        var deck = ToyDeck(cost: 10);
        var options = new GoldfishOptions { Seed = 17 };
        var settings = Settings with { ComparisonGames = 64 };
        int[] brackets = [3, 4, 5];
        var expected = brackets.ToDictionary(bracket => bracket,
            bracket => new GoldfishLearning(deck, options, settings).Run(bracket, default, keptTables: []));

        Assert.Equal("Wins at this bracket", expected[3].Score);
        Assert.True(expected[3].RoundsKept > 0);
        Assert.Contains(expected.Values, report => report.Score == "Speed without rivals");

        foreach (var order in new[] { brackets, brackets.Reverse().ToArray() })
        {
            var learning = new GoldfishLearning(deck, options, settings);
            foreach (int bracket in order)
            {
                Assert.Equal(JsonSerializer.Serialize(expected[bracket]), JsonSerializer.Serialize(learning.Run(bracket, default)));
            }
        }
    }

    /// <summary>Checks that a second run cannot use a different instance's speed practice.</summary>
    [Fact]
    public void SpeedTrainingBelongsToItsLearningInstance()
    {
        var deck = Deck([Blank], []);
        var settings = new GoldfishLearnSettings(1, 37, 37, 2, 2) { Workers = 1 };
        var first = new GoldfishLearning(deck, new() { Seed = 17 }, settings).Run(5, default);

        var second = new GoldfishLearning(deck, new() { Seed = 29 },
            settings with { PracticeSamples = 19 }).Run(5, default);

        Assert.Equal(37, Assert.Single(first.UsableSamples));
        Assert.Equal(19, Assert.Single(second.UsableSamples));
        Assert.Equal(0, second.RoundsKept);
    }

    /// <summary>Checks that speed reports own their lists and arrays even when practice is reused.</summary>
    [Fact]
    public void SpeedReportsOwnTheirSampleCountsAndHelpfulArrays()
    {
        var options = new GoldfishOptions
        {
            Seed = 17,
            Pod = [PodArchetype.Combo, PodArchetype.Combo, PodArchetype.Combo],
        };
        var learning = new GoldfishLearning(ToyDeck(cost: 10), options,
            Settings with { ComparisonGames = 4 });
        var first = learning.Run(5, default);
        var second = learning.Run(4, default);

        Assert.Equal("Speed without rivals", first.Score);
        Assert.Equal(first.Score, second.Score);
        Assert.True(first.RoundsKept > 0);
        Assert.NotSame(first.UsableSamples, second.UsableSamples);
        var firstHelpful = Assert.IsAssignableFrom<IReadOnlyDictionary<string, string[]>>(first.HelpfulCards);
        var secondHelpful = Assert.IsAssignableFrom<IReadOnlyDictionary<string, string[]>>(second.HelpfulCards);
        foreach (var (threat, cards) in firstHelpful)
        {
            Assert.Equal(cards, secondHelpful[threat]);
            Assert.NotSame(cards, secondHelpful[threat]);
        }
    }

    /// <summary>Constructs a small deck with predictable choices for learning tests.</summary>
    internal static GoldfishDeck ToyDeck(int cost = 6)
    {
        var decoy = Spell("Decoy", cost) with { IsPermanent = true, Effects = [new Effect(EffectKind.LifeGain, Trigger.Resolution, 1)] };
        var win = Spell("Win", cost) with { Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 60)] };
        return new([decoy], Enumerable.Repeat(Land, 46).Concat(Enumerable.Repeat(win, 14)).ToArray(), []);
    }

    /// <summary>Records the opening-hand choices made by the tested policy.</summary>
    private sealed class OpeningRecorder : GoldfishChooser
    {
        internal List<GoldfishOpeningHand> Hands { get; } = [];

        /// <summary>Stores the opening decision and returns the fixture's selection.</summary>
        internal override int Choose(GoldfishDecision decision)
        {
            if (decision.Kind == GoldfishDecisionKind.OpeningHand)
            {
                Hands.Add(decision.OpeningHand);
                return Hands.Count < 3 ? 1 : 0;
            }

            return decision.DefaultId;
        }
    }
}
