using System.Net;
using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.MeasuredStyleExtraction;
using DeckFlow.Core.Models;
using DeckFlow.Core.Storage;
using DeckFlow.Web.Services;
using DeckFlow.Studio.Services.CreatorStyle;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Data.Sqlite;
using RestSharp;
using Xunit;

namespace DeckFlow.Studio.Tests.Services.CreatorStyle;

/// <summary>
/// Automated fixture coverage for the measured-style extractor.
/// The reduced Snail seed corpus below is automated and deterministic; the live 39-deck crawl is manual-only.
/// </summary>
public sealed class MeasuredStyleProfileBuilderTests
{
    private const string CurationSlug = "curation";
    private const string CurationPlatform = BrambleSeedCorpusFixture.Platform;
    private const string FirstDeckId = CurationSlug + "-current-1";
    private const string BudgetDeckId = CurationSlug + "-budget-1";
    private const string NearDuplicateId = CurationSlug + "-secondary-2";

    private static readonly SortedDictionary<string, double> ExpectedNoExclusionsMetrics = new(StringComparer.Ordinal)
    {
        ["category_ratio:blink"] = 0.125d,
        ["category_ratio:blink.Distribution.EffectiveSampleSize"] = 4d,
        ["category_ratio:blink.Distribution.Max"] = 0.4d,
        ["category_ratio:blink.Distribution.Mean"] = 0.125d,
        ["category_ratio:blink.Distribution.Min"] = 0d,
        ["category_ratio:blink.Distribution.StdDev"] = 0.1713913650100261d,
        ["category_ratio:blink.NumDecks"] = 5d,
        ["category_ratio:draw"] = 0.25d,
        ["category_ratio:draw.Distribution.EffectiveSampleSize"] = 4d,
        ["category_ratio:draw.Distribution.Max"] = 0.6d,
        ["category_ratio:draw.Distribution.Mean"] = 0.25d,
        ["category_ratio:draw.Distribution.Min"] = 0.2d,
        ["category_ratio:draw.Distribution.StdDev"] = 0.1322875655532295d,
        ["category_ratio:draw.NumDecks"] = 5d,
        ["category_ratio:ramp"] = 0.07500000000000001d,
        ["category_ratio:ramp.Distribution.EffectiveSampleSize"] = 4d,
        ["category_ratio:ramp.Distribution.Max"] = 0.2d,
        ["category_ratio:ramp.Distribution.Mean"] = 0.07500000000000001d,
        ["category_ratio:ramp.Distribution.Min"] = 0d,
        ["category_ratio:ramp.Distribution.StdDev"] = 0.09682458365518543d,
        ["category_ratio:ramp.NumDecks"] = 5d,
        ["category_ratio:removal"] = 0.1d,
        ["category_ratio:removal.Distribution.EffectiveSampleSize"] = 4d,
        ["category_ratio:removal.Distribution.Max"] = 0.2d,
        ["category_ratio:removal.Distribution.Mean"] = 0.1d,
        ["category_ratio:removal.Distribution.Min"] = 0d,
        ["category_ratio:removal.Distribution.StdDev"] = 0.1d,
        ["category_ratio:removal.NumDecks"] = 5d,
        ["category_ratio:sacrifice"] = 0.05d,
        ["category_ratio:sacrifice.Distribution.EffectiveSampleSize"] = 4d,
        ["category_ratio:sacrifice.Distribution.Max"] = 0.2d,
        ["category_ratio:sacrifice.Distribution.Mean"] = 0.05d,
        ["category_ratio:sacrifice.Distribution.Min"] = 0d,
        ["category_ratio:sacrifice.Distribution.StdDev"] = 0.08660254037844388d,
        ["category_ratio:sacrifice.NumDecks"] = 5d,
        ["category_ratio:tokens"] = 0.1d,
        ["category_ratio:tokens.Distribution.EffectiveSampleSize"] = 4d,
        ["category_ratio:tokens.Distribution.Max"] = 0.2d,
        ["category_ratio:tokens.Distribution.Mean"] = 0.1d,
        ["category_ratio:tokens.Distribution.Min"] = 0d,
        ["category_ratio:tokens.Distribution.StdDev"] = 0.1d,
        ["category_ratio:tokens.NumDecks"] = 5d,
        ["category_ratio:value"] = 0.1d,
        ["category_ratio:value.Distribution.EffectiveSampleSize"] = 4d,
        ["category_ratio:value.Distribution.Max"] = 0.4d,
        ["category_ratio:value.Distribution.Mean"] = 0.1d,
        ["category_ratio:value.Distribution.Min"] = 0d,
        ["category_ratio:value.Distribution.StdDev"] = 0.17320508075688776d,
        ["category_ratio:value.NumDecks"] = 5d,
        ["combo_density:included_per_deck"] = 0.25d,
        ["combo_density:included_per_deck.Distribution.EffectiveSampleSize"] = 4d,
        ["combo_density:included_per_deck.Distribution.Max"] = 1d,
        ["combo_density:included_per_deck.Distribution.Mean"] = 0.25d,
        ["combo_density:included_per_deck.Distribution.Min"] = 0d,
        ["combo_density:included_per_deck.Distribution.StdDev"] = 0.4330127018922193d,
        ["combo_density:included_per_deck.NumDecks"] = 5d,
        ["karsten:health_score"] = 0d,
        ["karsten:health_score.Distribution.EffectiveSampleSize"] = 4d,
        ["karsten:health_score.Distribution.Max"] = 0d,
        ["karsten:health_score.Distribution.Mean"] = 0d,
        ["karsten:health_score.Distribution.Min"] = 0d,
        ["karsten:health_score.Distribution.StdDev"] = 0d,
        ["karsten:health_score.NumDecks"] = 5d,
        ["karsten:land_delta"] = 37.54552916666667d,
        ["karsten:land_delta.Distribution.EffectiveSampleSize"] = 4d,
        ["karsten:land_delta.Distribution.Max"] = 38.32260000000001d,
        ["karsten:land_delta.Distribution.Mean"] = 37.54552916666667d,
        ["karsten:land_delta.Distribution.Min"] = 36.9014d,
        ["karsten:land_delta.Distribution.StdDev"] = 0.5320765593897964d,
        ["karsten:land_delta.NumDecks"] = 5d,
        ["karsten:target_lands"] = 24.204470833333332d,
        ["karsten:target_lands.Distribution.EffectiveSampleSize"] = 4d,
        ["karsten:target_lands.Distribution.Max"] = 25.098599999999998d,
        ["karsten:target_lands.Distribution.Mean"] = 24.204470833333332d,
        ["karsten:target_lands.Distribution.Min"] = 23.30935d,
        ["karsten:target_lands.Distribution.StdDev"] = 0.7369978844737274d,
        ["karsten:target_lands.NumDecks"] = 5d,
        ["lift:blink|tokens"] = 4.999999999999999d,
        ["lift:blink|tokens.NumDecks"] = 5d,
        ["lift:draw|ramp"] = 2d,
        ["lift:draw|ramp.NumDecks"] = 5d,
        ["lift:draw|removal"] = 3.3333333333333335d,
        ["lift:draw|removal.NumDecks"] = 5d,
    };

    private static void ClearPool(string path) => SqliteConnection.ClearPool(new SqliteConnection($"Data Source={Path.GetFullPath(path)}"));

    [Fact]
    public async Task MeasureAsync_NoExclusions_MatchesPreviousMetrics()
    {
        const string slug = "baseline-capture";
        const string nearDuplicateId = "snail-secondary-2";
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await TestHarness.CreateAsync(now);

        // Why: Omitting the near-duplicate leaves five distinct decks across all three weighted folders.
        IReadOnlyList<CreatorDeckSample> samples = BrambleSeedCorpusFixture.Samples
            .Where(sample => sample.DeckId != nearDuplicateId)
            .OrderBy(sample => sample.DeckId, StringComparer.Ordinal)
            .ToArray();

        // Why: All listings share the Archidekt platform, so ordinal ID order matches (platform, deck id) order.
        IReadOnlyList<ArchidektDeckSummary> summaries = BrambleSeedCorpusFixture.DeckSummaries
            .Where(summary => summary.Id != nearDuplicateId)
            .OrderBy(summary => summary.Id, StringComparer.Ordinal)
            .ToArray();
        await harness.SeedExtractionCorpusAsync(slug, slug, summaries, samples);
        await harness.SeedCategoriesAsync();
        await harness.SeedBaselineAsync();

        // Why: Give the Teysa deck an included combo so the baseline captures nonzero combo density.
        var comboService = new FakeCommanderSpellbookService(new Dictionary<string, CommanderSpellbookResult?>(StringComparer.Ordinal)
        {
            ["builder-general-current-1"] = new CommanderSpellbookResult(
                [new SpellbookCombo(["Viscera Seer"], ["Loop"], "Loop line")],
                [])
        });
        var builder = harness.CreateBuilder(comboService);
        await builder.BuildDetailedAsync(slug, BrambleSeedCorpusFixture.Platform);

        // Why: Read back the numeric fields saved by the profile store so the baseline covers the round trip.
        CreatorStyleProfile? stored = await harness.ProfileStore.GetBySlugAsync(slug);
        Assert.NotNull(stored);
        var actual = new SortedDictionary<string, double>(StringComparer.Ordinal);
        foreach (MeasuredMetric metric in stored.MeasuredMetrics)
        {
            actual.Add(metric.Metric, metric.Value);
            actual.Add($"{metric.Metric}.NumDecks", metric.NumDecks);
            if (metric.Distribution is MetricDistribution distribution)
            {
                actual.Add($"{metric.Metric}.Distribution.Mean", distribution.Mean);
                actual.Add($"{metric.Metric}.Distribution.Min", distribution.Min);
                actual.Add($"{metric.Metric}.Distribution.Max", distribution.Max);
                actual.Add($"{metric.Metric}.Distribution.StdDev", distribution.StdDev);
                if (distribution.EffectiveSampleSize is double effectiveSampleSize)
                {
                    actual.Add($"{metric.Metric}.Distribution.EffectiveSampleSize", effectiveSampleSize);
                }
            }
        }

        // Why: Round-trip double literals let the first failure seed the expected dictionary without rounding.
        string initializer = string.Join(
            Environment.NewLine,
            actual.Select(entry => FormattableString.Invariant($"    [\"{entry.Key}\"] = {entry.Value:R}d,")));
        Assert.True(
            ExpectedNoExclusionsMetrics.SequenceEqual(actual),
            $"Persisted metrics differ from the baseline. Actual C# initializer:{Environment.NewLine}{{{Environment.NewLine}{initializer}{Environment.NewLine}}}");
    }

    /// <summary>Verifies that an automatic reason excludes a near-duplicate by default.</summary>
    [Fact]
    public async Task MeasureAsync_NearDuplicate_ExcludedByDefaultWithReason()
    {
        await using var harness = await CreateCurationHarnessAsync();
        var builder = CreateCurationBuilder(harness);

        MeasuredStyleBuildResult result = await builder.BuildDetailedAsync(CurationSlug, CurationPlatform);

        // Why: Six decks are eligible for measurement before the automatic exclusion removes one.
        Assert.Equal(5, result.Profile.MinDecks);
        Assert.False(result.Profile.InsufficientSample);
        Assert.Equal(NearDuplicateId, Assert.Single(result.ExcludedDeckIds));
        Assert.DoesNotContain(result.Samples, sample => sample.DeckId == NearDuplicateId);
        CreatorDeckSelection selection = Assert.Single(await harness.CacheStore.GetSelectionsAsync(CurationSlug));
        Assert.Equal(NearDuplicateId, selection.DeckId);
        Assert.Equal(CurationPlatform, selection.Platform);
        Assert.Equal("near-precon", selection.AutoExclusionReason);
        Assert.Null(selection.IncludedOverride);
    }

    /// <summary>Verifies the automatic exclusion boundary using the measured sample and metric counts.</summary>
    [Theory]
    [InlineData(89, true)]
    [InlineData(90, false)]
    public async Task MeasureAsync_UndersizedDeck_UsesNinetyCardBoundary(int cardCount, bool excluded)
    {
        await using var harness = await CreateCurationHarnessAsync(budgetDeckSize: cardCount);
        var builder = CreateCurationBuilder(harness);

        MeasuredStyleBuildResult result = await builder.BuildDetailedAsync(CurationSlug, CurationPlatform);

        var selections = await harness.CacheStore.GetSelectionsAsync(CurationSlug);
        if (excluded)
        {
            Assert.Equal("undersized", Assert.Single(selections, selection => selection.DeckId == BudgetDeckId).AutoExclusionReason);
            Assert.Contains(BudgetDeckId, result.ExcludedDeckIds);
            Assert.DoesNotContain(result.Samples, sample => sample.DeckId == BudgetDeckId);
            Assert.True(result.Profile.InsufficientSample);
        }
        else
        {
            Assert.DoesNotContain(selections, selection => selection.DeckId == BudgetDeckId);
            Assert.DoesNotContain(BudgetDeckId, result.ExcludedDeckIds);
            Assert.Equal(90, Assert.Single(result.Samples, sample => sample.DeckId == BudgetDeckId).CardCount);
            Assert.False(result.Profile.InsufficientSample);
            Assert.All(result.Profile.MeasuredMetrics, metric => Assert.Equal(5, metric.NumDecks));
        }

        Assert.Equal(excluded ? 4 : 5, result.Profile.MinDecks);
    }

    [Fact]
    public async Task MeasureAsync_UndersizedDraft_DoesNotExcludeFinishedTwin()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await TestHarness.CreateAsync(now);
        var original = BrambleSeedCorpusFixture.Samples.Single(sample => sample.DeckId == "snail-current-1");

        // Why: The draft sorts first and shares every card name with the finished deck.
        var draft = PadCurationDeck(original, 89);
        var finished = PadCurationDeck(original) with { DeckId = "snail-secondary-2" };
        var summaries = BrambleSeedCorpusFixture.DeckSummaries
            .Where(summary => summary.Id == draft.DeckId || summary.Id == finished.DeckId)
            .Select(summary => summary with { Size = summary.Id == draft.DeckId ? draft.CardCount : finished.CardCount })
            .ToArray();
        await harness.SeedSourceAsync(CurationSlug, CurationSlug, summaries, [draft, finished]);
        await harness.SeedCategoriesAsync();
        await harness.SeedBaselineAsync();
        var builder = CreateCurationBuilder(harness);

        MeasuredStyleBuildResult result = await builder.BuildDetailedAsync(CurationSlug, CurationPlatform);

        Assert.Equal(FirstDeckId, Assert.Single(result.ExcludedDeckIds));
        var counted = Assert.Single(result.Samples);
        Assert.Equal(NearDuplicateId, counted.DeckId);
        Assert.Equal(100, counted.CardCount);
        Assert.Equal(1, result.Profile.MinDecks);
        var selection = Assert.Single(await harness.CacheStore.GetSelectionsAsync(CurationSlug));
        Assert.Equal(FirstDeckId, selection.DeckId);
        Assert.Equal("undersized", selection.AutoExclusionReason);
    }

    /// <summary>Verifies reason precedence and confirms that an owner override still counts the deck.</summary>
    [Fact]
    public async Task MeasureAsync_UndersizedNearDuplicate_PrefersUndersizedAndHonorsOwnerOverride()
    {
        await using var harness = await CreateCurationHarnessAsync(nearDuplicateDeckSize: 89);
        var builder = CreateCurationBuilder(harness);

        MeasuredStyleBuildResult result = await builder.BuildDetailedAsync(CurationSlug, CurationPlatform);

        Assert.Equal(NearDuplicateId, Assert.Single(result.ExcludedDeckIds));
        Assert.DoesNotContain(result.Samples, sample => sample.DeckId == NearDuplicateId);
        var selection = Assert.Single(await harness.CacheStore.GetSelectionsAsync(CurationSlug));
        Assert.Equal(NearDuplicateId, selection.DeckId);
        Assert.Equal("undersized", selection.AutoExclusionReason);
        Assert.True(await harness.CacheStore.SetIncludedOverrideAsync(CurationSlug, NearDuplicateId, true));

        result = await builder.BuildDetailedFromCacheAsync(CurationSlug, CurationPlatform);

        Assert.Empty(result.ExcludedDeckIds);
        var sample = Assert.Single(result.Samples, sample => sample.DeckId == NearDuplicateId);
        Assert.Equal(89, sample.CardCount);
        Assert.Equal("near-precon", sample.ConfidenceMarker);
        selection = Assert.Single(await harness.CacheStore.GetSelectionsAsync(CurationSlug));
        Assert.Equal("undersized", selection.AutoExclusionReason);
        Assert.Equal(true, selection.IncludedOverride);
        Assert.Equal(6, result.Profile.MinDecks);
        Assert.All(result.Profile.MeasuredMetrics, metric => Assert.Equal(6, metric.NumDecks));
    }

    /// <summary>Verifies that an owner can count a near-duplicate while preserving its reason.</summary>
    [Fact]
    public async Task MeasureAsync_NearDuplicateOwnerIncluded_Counts()
    {
        await using var harness = await CreateCurationHarnessAsync();
        var builder = CreateCurationBuilder(harness);
        await builder.BuildDetailedAsync(CurationSlug, CurationPlatform);
        Assert.True(await harness.CacheStore.SetIncludedOverrideAsync(CurationSlug, NearDuplicateId, true));

        MeasuredStyleBuildResult result = await builder.BuildDetailedFromCacheAsync(CurationSlug, CurationPlatform);

        // Why: The owner's opt-in restores the one automatically excluded deck to the five counted by default.
        Assert.Equal(6, result.Profile.MinDecks);
        Assert.Empty(result.ExcludedDeckIds);
        Assert.Contains(result.Samples, sample => sample.DeckId == NearDuplicateId);
        CreatorDeckSelection selection = Assert.Single(await harness.CacheStore.GetSelectionsAsync(CurationSlug));
        Assert.True(selection.IncludedOverride);
        Assert.Equal("near-precon", selection.AutoExclusionReason);
    }

    /// <summary>Verifies that an owner exclusion can drop the profile below its deck floor.</summary>
    [Fact]
    public async Task MeasureAsync_OwnerExcluded_NotCountedAndMinDecksDrops()
    {
        await using var harness = await CreateCurationHarnessAsync();
        var builder = CreateCurationBuilder(harness);
        MeasuredStyleBuildResult initial = await builder.BuildDetailedAsync(CurationSlug, CurationPlatform);
        // Why: The automatic exclusion takes the count from six to five. The owner then removes a second deck.
        Assert.Equal(5, initial.Profile.MinDecks);
        Assert.True(await harness.CacheStore.SetIncludedOverrideAsync(CurationSlug, FirstDeckId, false));

        MeasuredStyleBuildResult result = await builder.BuildDetailedFromCacheAsync(CurationSlug, CurationPlatform);

        Assert.Equal(4, result.Profile.MinDecks);
        Assert.True(result.Profile.InsufficientSample);
        Assert.Equal(new[] { FirstDeckId, NearDuplicateId }, result.ExcludedDeckIds);
        Assert.DoesNotContain(result.Samples, sample => sample.DeckId == FirstDeckId);
        Assert.All(result.Profile.MeasuredMetrics, metric => Assert.Equal(4, metric.NumDecks));
    }

    /// <summary>Verifies that crawl order and owner exclusions leave the same automatic reason.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MeasureAsync_NearPreconMark_SameForCrawlAndServeOrder(bool crossPlatform)
    {
        // Why: The fake lists the near-precon ahead of its match, while the cache reads decks by ascending ID.
        await using var harness = await CreateCurationHarnessAsync(
            [.. BrambleSeedCorpusFixture.DeckSummaries.Reverse()
                .Where(summary => !crossPlatform || summary.Id != "snail-secondary-2")]);
        const string moxfield = "moxfield";
        string expectedDuplicateId = crossPlatform ? "aaa-near-duplicate" : NearDuplicateId;
        if (crossPlatform)
        {
            // Why: Sorting by deck ID alone would put the Moxfield deck first and flag its Archidekt match.
            CreatorDeckSample duplicate = PadCurationDeck(
                BrambleSeedCorpusFixture.Samples.Single(sample => sample.DeckId == "snail-secondary-2"));
            Assert.True(await harness.CacheStore.AddManualDeckAsync(CurationSlug, new CreatorDeckCacheEntry
            {
                CreatorSlug = CurationSlug,
                Platform = moxfield,
                DeckId = expectedDuplicateId,
                ContentHash = "cross-platform-near-duplicate",
                Size = duplicate.CardCount,
                ConfidenceMarker = "ok",
                Entries = duplicate.Entries,
                CachedUtc = harness.Now
            }, $"https://moxfield.com/decks/{expectedDuplicateId}"));
        }

        var builder = CreateCurationBuilder(harness);
        MeasuredStyleBuildResult crawled = await builder.BuildDetailedAsync(CurationSlug, CurationPlatform);
        MeasuredStyleBuildResult cached = await builder.BuildDetailedFromCacheAsync(CurationSlug, CurationPlatform);

        Assert.Equal(expectedDuplicateId, Assert.Single(crawled.ExcludedDeckIds));
        Assert.Equal(crawled.ExcludedDeckIds, cached.ExcludedDeckIds);
        Assert.Equal(crawled.Samples.Select(sample => sample.DeckId), cached.Samples.Select(sample => sample.DeckId));
        Assert.True(await harness.CacheStore.SetIncludedOverrideAsync(CurationSlug, FirstDeckId, false));
        await builder.BuildDetailedFromCacheAsync(CurationSlug, CurationPlatform);
        CreatorDeckSelection reason = Assert.Single(await harness.CacheStore.GetSelectionsAsync(CurationSlug),
            selection => selection.AutoExclusionReason is not null);
        Assert.Equal(expectedDuplicateId, reason.DeckId);
        Assert.Equal(crossPlatform ? moxfield : CurationPlatform, reason.Platform);
        Assert.Equal("near-precon", reason.AutoExclusionReason);
    }

    /// <summary>Verifies that counted decks persist the per-deck inputs to measured aggregates.</summary>
    [Fact]
    public async Task MeasureAsync_WritesPerDeckMetricsForCountedDecksOnly()
    {
        await using var harness = await CreateCurationHarnessAsync();
        var cards = TestHarness.BuildScryfallCardMap();
        cards["Swamp"] = cards["Swamp"] with { ProducedMana = ["B"] };
        cards["Command Tower"] = cards["Command Tower"] with { ProducedMana = ["W", "B"] };
        var scryfallResolver = new FakeScryfallCardResolver(cards);
        var builder = CreateCurationBuilder(harness, scryfallResolver);

        MeasuredStyleBuildResult result = await builder.BuildDetailedAsync(CurationSlug, CurationPlatform);
        IReadOnlyList<CreatorDeckMetricValue> rows = await harness.CacheStore.GetDeckMetricsAsync(CurationSlug);

        string[] expectedMetricNames = result.Profile.MeasuredMetrics
            .Select(metric => metric.Metric)
            .Where(metric => !metric.StartsWith("lift:", StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(result.Samples.Select(sample => sample.DeckId), rows.Select(row => row.DeckId).Distinct());
        foreach (IGrouping<string, CreatorDeckMetricValue> deck in rows.GroupBy(row => row.DeckId))
        {
            Assert.Equal(expectedMetricNames, deck.Select(row => row.Metric));
            Assert.All(deck, row =>
            {
                Assert.Equal(CurationPlatform, row.Platform);
                Assert.Equal(result.Profile.UpdatedUtc, row.MeasuredUtc);
            });
        }

        CreatorDeckMetricValue[] firstDeck = rows.Where(row => row.DeckId == FirstDeckId).ToArray();
        double Value(string metric) => Assert.Single(firstDeck, row => row.Metric == metric).Value;
        // Why: One Viscera Seer contributes to sacrifice. Staple stripping leaves five original cards and ten fillers.
        Assert.Equal(1d / 15d, Value("category_ratio:sacrifice"), 12);
        // Why: The fake Spellbook result provides one included combo for this deck.
        Assert.Equal(1d, Value("combo_density:included_per_deck"));
        // Why: Delta plus target recovers the actual land count, including the Swamps added to reach 100 cards.
        Assert.Equal(83d, Value("karsten:land_delta") + Value("karsten:target_lands"), 10);
        Assert.Contains(firstDeck, row => row.Metric == "karsten:health_score");
        // Why: White and black sources give this deck a nonzero computed score, so persisting zero fails.
        CreatorDeckSample firstSample = Assert.Single(result.Samples, sample => sample.DeckId == FirstDeckId);
        var report = await CreatorStyleDeckAnalysis.AnalyzeDeckAsync(
            firstSample.Entries,
            (request, token) => scryfallResolver.ExecuteCollectionAsync(request, token),
            scryfallResolver.SearchFallbackCardAsync,
            _ => { },
            "in the per-deck metric fixture.",
            default);
        double expectedHealthScore = CreatorStyleDeckAnalysis.ToHealthScore(report.Health);
        Assert.True(expectedHealthScore > 0);
        Assert.Equal(expectedHealthScore, Value("karsten:health_score"));
        Assert.DoesNotContain(rows, row => row.DeckId == NearDuplicateId);
    }

    /// <summary>Verifies that only counted decks contribute their folder weights.</summary>
    [Fact]
    public async Task MeasureAsync_FolderWeightsAppliedAfterSelection()
    {
        await using var harness = await CreateCurationHarnessAsync();
        var builder = CreateCurationBuilder(harness);
        MeasuredStyleBuildResult initial = await builder.BuildDetailedAsync(CurationSlug, CurationPlatform);
        foreach (CreatorDeckSample sample in initial.Samples)
        {
            if (sample.DeckId != FirstDeckId && sample.DeckId != BudgetDeckId)
            {
                Assert.True(await harness.CacheStore.SetIncludedOverrideAsync(CurationSlug, sample.DeckId, false));
            }
        }

        MeasuredStyleBuildResult result = await builder.BuildDetailedFromCacheAsync(CurationSlug, CurationPlatform);

        Assert.Equal(new[] { BudgetDeckId, FirstDeckId }, result.Samples.Select(sample => sample.DeckId));
        MeasuredMetric combo = Assert.Single(result.Profile.MeasuredMetrics, metric => metric.Metric == "combo_density:included_per_deck");
        Assert.Equal(2, combo.NumDecks);
        Assert.Equal(2d / 3d, combo.Value, 12);
        Assert.Equal(1.5, combo.Distribution?.EffectiveSampleSize);
    }

    /// <summary>Verifies that an empty counted set keeps zero aggregates and removes previous deck metrics.</summary>
    [Fact]
    public async Task MeasureAsync_AllExcluded_KeepsZeroAggregatesClearsPerDeckRows()
    {
        await using var harness = await CreateCurationHarnessAsync();
        var builder = CreateCurationBuilder(harness);
        MeasuredStyleBuildResult initial = await builder.BuildDetailedAsync(CurationSlug, CurationPlatform);
        Assert.NotEmpty(await harness.CacheStore.GetDeckMetricsAsync(CurationSlug));
        foreach (CreatorDeckSample sample in initial.Samples)
        {
            Assert.True(await harness.CacheStore.SetIncludedOverrideAsync(CurationSlug, sample.DeckId, false));
        }

        MeasuredStyleBuildResult result = await builder.BuildDetailedFromCacheAsync(CurationSlug, CurationPlatform);
        CreatorStyleProfile? stored = await harness.ProfileStore.GetBySlugAsync(CurationSlug);

        Assert.Empty(result.Samples);
        Assert.Equal(6, result.ExcludedDeckIds.Count);
        Assert.NotNull(stored);
        Assert.Equal(0, stored.MinDecks);
        Assert.True(stored.InsufficientSample);
        Assert.Equal(
            new[] { "combo_density:included_per_deck", "karsten:health_score", "karsten:land_delta", "karsten:target_lands" },
            stored.MeasuredMetrics.Select(metric => metric.Metric));
        Assert.All(stored.MeasuredMetrics, metric =>
        {
            Assert.Equal(0d, metric.Value);
            Assert.Equal(0, metric.NumDecks);
        });
        Assert.Empty(await harness.CacheStore.GetDeckMetricsAsync(CurationSlug));
    }

    /// <summary>Verifies that shared raw IDs do not transfer curation between platforms.</summary>
    [Theory]
    [InlineData(100, true)]
    [InlineData(89, false)]
    public async Task MeasureAsync_CrossPlatformCollision_PersistsOnlyForCachedDeck(int cardCount, bool countUncached)
    {
        const string cachedPlatform = "moxfield";
        await using var harness = await CreateCurationHarnessAsync(
            [.. BrambleSeedCorpusFixture.DeckSummaries.Where(summary => summary.Id is "snail-current-1" or "snail-secondary-2")],
            nearDuplicateDeckSize: cardCount);
        CreatorDeckSample distinctDeck = PadCurationDeck(
            BrambleSeedCorpusFixture.Samples.Single(sample => sample.DeckId == "snail-budget-1"));
        // Why: The manual deck owns the shared cache ID, while the Archidekt copy is an uncached near-precon.
        Assert.True(await harness.CacheStore.AddManualDeckAsync(CurationSlug, new CreatorDeckCacheEntry
        {
            CreatorSlug = CurationSlug,
            Platform = cachedPlatform,
            DeckId = NearDuplicateId,
            ContentHash = "cached-manual",
            Size = distinctDeck.CardCount,
            ConfidenceMarker = "ok",
            Entries = distinctDeck.Entries,
            CachedUtc = harness.Now
        }, $"https://moxfield.com/decks/{NearDuplicateId}"));
        var builder = CreateCurationBuilder(harness);

        MeasuredStyleBuildResult initial = await builder.BuildDetailedAsync(CurationSlug, CurationPlatform);

        // Why: An uncached near-duplicate still counts if it meets the minimum deck size.
        Assert.Equal(countUncached ? 3 : 2, initial.Profile.MinDecks);
        Assert.Equal(countUncached, initial.Samples.Any(sample =>
            sample.Platform == CurationPlatform && sample.DeckId == NearDuplicateId));
        Assert.Empty(await harness.CacheStore.GetSelectionsAsync(CurationSlug));
        CreatorDeckMetricValue[] collisionRows = (await harness.CacheStore.GetDeckMetricsAsync(CurationSlug))
            .Where(row => row.DeckId == NearDuplicateId).ToArray();
        Assert.NotEmpty(collisionRows);
        Assert.All(collisionRows, row => Assert.Equal(cachedPlatform, row.Platform));

        Assert.True(await harness.CacheStore.SetIncludedOverrideAsync(CurationSlug, NearDuplicateId, false));
        MeasuredStyleBuildResult result = await builder.BuildDetailedAsync(CurationSlug, CurationPlatform);
        // Why: The owner override applies only to the manual deck that owns the shared cache ID.
        Assert.Equal(countUncached ? 2 : 1, result.Profile.MinDecks);
        Assert.All(result.Samples, sample => Assert.Equal(CurationPlatform, sample.Platform));
        Assert.Equal(countUncached, result.Samples.Any(sample => sample.DeckId == NearDuplicateId));
        Assert.DoesNotContain(await harness.CacheStore.GetDeckMetricsAsync(CurationSlug), row => row.DeckId == NearDuplicateId);
    }

    [Fact]
    public async Task MeasureAsync_ManualOversizedSkip_ExcludesRetainedCacheDeck()
    {
        await using var harness = await CreateCurationHarnessAsync();
        const string deckId = "manual";
        var sample = PadCurationDeck(BrambleSeedCorpusFixture.Samples[0]);
        Assert.True(await harness.CacheStore.AddManualDeckAsync(CurationSlug, new CreatorDeckCacheEntry
        {
            CreatorSlug = CurationSlug,
            Platform = CurationPlatform,
            DeckId = deckId,
            DeckName = "Manual Deck",
            ContentHash = "manual-hash",
            Size = sample.CardCount,
            ConfidenceMarker = "cached",
            Entries = sample.Entries,
            CachedUtc = harness.Now
        }, $"https://{CurationPlatform}.com/decks/{deckId}"));
        var builder = harness.CreateBuilder(new NoComboCommanderSpellbookService());
        var beforeSkip = await builder.BuildDetailedFromCacheAsync(CurationSlug, CurationPlatform);
        Assert.Equal(deckId, Assert.Single(beforeSkip.Samples).DeckId);

        // Why: Ignoring empty-account manual skips in measurement would count the retained cached deck again.
        Assert.True(await harness.CacheStore.ReplaceSkippedForAccountAsync(
            CurationSlug, CurationPlatform, string.Empty,
            [new CreatorSkippedDeck
            {
                Platform = CurationPlatform,
                AccountUsername = string.Empty,
                DeckId = deckId,
                CardCount = 106,
                Reason = "oversized",
                SeenUtc = harness.Now
            }],
            merge: true));

        var afterSkip = await builder.BuildDetailedFromCacheAsync(CurationSlug, CurationPlatform);

        Assert.Equal(0, afterSkip.Profile.MinDecks);
        Assert.Empty(afterSkip.Samples);
        Assert.Equal(deckId, Assert.Single(afterSkip.ExcludedDeckIds));
    }

    /// <summary>Verifies that a skip takes precedence over both a cached deck and an owner opt-in.</summary>
    [Fact]
    public async Task MeasureAsync_SkippedRowOnCachedDeck_NotCounted()
    {
        await using var harness = await CreateCurationHarnessAsync();
        var builder = CreateCurationBuilder(harness);
        await builder.BuildDetailedAsync(CurationSlug, CurationPlatform);
        Assert.True(await harness.CacheStore.SetIncludedOverrideAsync(CurationSlug, FirstDeckId, true));
        Assert.True(await harness.CacheStore.SetIncludedOverrideAsync(CurationSlug, NearDuplicateId, false));
        // Why: A newer oversized observation takes precedence over the retained cached deck and owner opt-in.
        Assert.True(await harness.CacheStore.ReplaceSkippedForAccountAsync(
            CurationSlug, CurationPlatform, CurationSlug,
            [new CreatorSkippedDeck
            {
                Platform = CurationPlatform,
                AccountUsername = CurationSlug,
                DeckId = FirstDeckId,
                CardCount = 106,
                Reason = "oversized",
                SeenUtc = harness.Now
            }],
            merge: false));

        MeasuredStyleBuildResult result = await builder.BuildDetailedFromCacheAsync(CurationSlug, CurationPlatform);

        Assert.Contains(await harness.CacheStore.GetByCreatorAsync(CurationSlug), entry => entry.DeckId == FirstDeckId);
        // Why: Six seeded decks minus the owner-excluded deck and the skipped deck leaves four counted decks.
        Assert.Equal(4, result.Profile.MinDecks);
        Assert.Equal(new[] { FirstDeckId, NearDuplicateId }, result.ExcludedDeckIds);
        Assert.DoesNotContain(result.Samples, sample => sample.DeckId == FirstDeckId);
        Assert.DoesNotContain(await harness.CacheStore.GetDeckMetricsAsync(CurationSlug), row => row.DeckId == FirstDeckId);
    }

    [Fact]
    public async Task MeasureAsync_SkippedCachedDeck_DoesNotFlagValidNearDuplicate()
    {
        await using var harness = await CreateCurationHarnessAsync();
        var builder = CreateCurationBuilder(harness);
        await builder.BuildDetailedAsync(CurationSlug, CurationPlatform);
        Assert.True(await harness.CacheStore.ReplaceSkippedForAccountAsync(
            CurationSlug, CurationPlatform, CurationSlug,
            [new CreatorSkippedDeck
            {
                Platform = CurationPlatform,
                AccountUsername = CurationSlug,
                DeckId = FirstDeckId,
                CardCount = 106,
                Reason = "oversized",
                SeenUtc = harness.Now
            }],
            merge: false));

        MeasuredStyleBuildResult result = await builder.BuildDetailedFromCacheAsync(CurationSlug, CurationPlatform);

        // Why: The assertion that the companion deck counts fails when the skipped earlier deck still flags it as near-precon.
        Assert.Contains(result.Samples, sample => sample.DeckId == NearDuplicateId);
        Assert.DoesNotContain(await harness.CacheStore.GetSelectionsAsync(CurationSlug),
            selection => selection.DeckId == NearDuplicateId && selection.AutoExclusionReason == "near-precon");
        Assert.Equal(FirstDeckId, Assert.Single(result.ExcludedDeckIds));
    }

    [Fact]
    public async Task BuildAsync_PersistsProfile_RoundTripsMetricsAndHandlesNullComboGracefully()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await TestHarness.CreateAsync(now);
        await harness.SeedExtractionCorpusAsync(
            "builder-general",
            "builder-general",
            BrambleSeedCorpusFixture.DeckSummaries,
            BrambleSeedCorpusFixture.Samples);
        await harness.SeedCategoriesAsync();
        await harness.SeedBaselineAsync();

        var comboService = new FakeCommanderSpellbookService(new Dictionary<string, CommanderSpellbookResult?>(StringComparer.Ordinal)
        {
            ["builder-general-current-1"] = new CommanderSpellbookResult(
                [new SpellbookCombo(["Viscera Seer"], ["Loop"], "Loop line"), new SpellbookCombo(["Skullclamp"], ["Cards"], "Clamp line")],
                []),
            ["builder-general-current-2"] = null
        });
        var builder = harness.CreateBuilder(comboService);

        var profile = await builder.BuildAsync("builder-general", BrambleSeedCorpusFixture.Platform);
        var stored = await harness.ProfileStore.GetBySlugAsync("builder-general");

        Assert.NotNull(stored);
        Assert.Equal(profile.Slug, stored!.Slug);
        Assert.Equal(profile.Platform, stored.Platform);
        Assert.Equal(profile.MinDecks, stored.MinDecks);
        Assert.Equal(profile.InsufficientSample, stored.InsufficientSample);
        Assert.Equal(profile.UpdatedUtc, stored.UpdatedUtc);
        Assert.True(profile.MeasuredMetrics.SequenceEqual(stored.MeasuredMetrics));
        Assert.Equal(BrambleSeedCorpusFixture.Samples.Count, stored.MinDecks);
        Assert.False(stored.InsufficientSample);
        Assert.NotEmpty(stored.MeasuredMetrics);
        Assert.All(stored.MeasuredMetrics.Where(metric => !metric.Metric.StartsWith("lift:", StringComparison.Ordinal)), metric =>
        {
            Assert.Equal(BrambleSeedCorpusFixture.Samples.Count, metric.NumDecks);
            Assert.NotNull(metric.Distribution);
            Assert.NotNull(metric.Distribution!.EffectiveSampleSize);
            Assert.Equal(5.0, metric.Distribution.EffectiveSampleSize!.Value);
        });

        var comboMetric = Assert.Single(stored.MeasuredMetrics, metric => metric.Metric == "combo_density:included_per_deck");
        // 0.4 is weighted by FolderWeight with a weight sum of 5.0, not 2 / 6.
        Assert.Equal(0.4, comboMetric.Value, 6);

        double targetLands = Assert.Single(stored.MeasuredMetrics, metric => metric.Metric == "karsten:target_lands").Value;
        double landDelta = Assert.Single(stored.MeasuredMetrics, metric => metric.Metric == "karsten:land_delta").Value;
        Assert.InRange(targetLands + landDelta, 55, 65);

        var liftMetric = stored.MeasuredMetrics.FirstOrDefault(metric => metric.Metric.StartsWith("lift:", StringComparison.Ordinal));
        Assert.NotNull(liftMetric);
        Assert.Null(liftMetric.Distribution);
        Assert.Contains(stored.MeasuredMetrics, metric => metric.Metric == "category_ratio:ramp");
    }

    [Fact]
    public async Task BuildDetailedAsync_UsesLocalLabelsSameBoardInferenceAndUntaggedBaselineDecks()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await TestHarness.CreateAsync(now);
        var shared = Entry("Shared Role Fixture") with { Category = "Draw", CategoryLabels = ["Ramp"] };
        var inferred = Entry("Inference Fixture") with { Category = "Removal", CategoryLabels = [] };
        await SeedCreatorAsync("creator-one", shared, inferred, Entry("Young Pyromancer"));
        await SeedCreatorAsync("creator-two", shared with { Category = "Removal", CategoryLabels = null },
            inferred with { Board = "commander" });

        string[] ids = ["810", "811", "812", "813", "814", "815"];
        var repository = harness.CategoryKnowledgeRepository;
        await repository.AddDeckIdsAsync(ids);
        foreach (var id in ids)
        {
            var entries = new List<DeckEntry>
            {
                inferred with { Category = null, CategoryLabels = id == "815" ? [] : ["Card Draw"] }
            };
            if (id == "810")
            {
                entries.Add(shared with { Board = "commander" });
                entries.Add(Entry("Optional Fixture") with { Board = "maybeboard", CategoryLabels = ["Blink"] });
            }

            await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, $"archidekt_live:{id}", entries);
            await repository.MarkDeckProcessedAsync(id, "Test Commander");
        }

        var builder = harness.CreateBuilder(
            new FakeCommanderSpellbookService(new Dictionary<string, CommanderSpellbookResult?>()),
            styleOptions: new CreatorStyleOptions { UseDeckCategoryLabels = true });
        var first = await builder.BuildDetailedAsync("creator-one", BrambleSeedCorpusFixture.Platform);
        var second = await builder.BuildDetailedAsync("creator-two", BrambleSeedCorpusFixture.Platform);

        // Why: Padding changes the entry counts, and SeedSourceAsync substitutes the creator slug into each deck ID.
        var firstDeck = Assert.Single(first.Samples, sample => sample.DeckId == "creator-one-roles");
        var firstCategories = CategoryCounter.CountPerDeck(firstDeck, first.CardCategories);
        Assert.Equal(3, firstCategories.Count);
        Assert.Equal(1, firstCategories["ramp"]);
        Assert.Equal(1, firstCategories["draw"]);
        Assert.Equal(1, firstCategories["tokens"]);

        var secondDeck = Assert.Single(second.Samples, sample => sample.DeckId == "creator-two-roles");
        Assert.Equal(new KeyValuePair<string, int>("removal", 1),
            Assert.Single(CategoryCounter.CountPerDeck(secondDeck, second.CardCategories)));
        Assert.Contains(first.Profile.MeasuredMetrics, metric => metric.Metric == "category_ratio:ramp");
        Assert.Contains(second.Profile.MeasuredMetrics, metric => metric.Metric == "category_ratio:removal");

        Assert.Equal(6, first.Baseline.TotalDecks);
        Assert.Equal(5, first.Baseline.DecksWithCategory["draw"]);
        Assert.Equal(1, first.Baseline.DecksWithCategory["ramp"]);
        Assert.DoesNotContain("blink", first.Baseline.DecksWithCategory.Keys);
        Assert.Equal(1, first.Baseline.DecksWithCategoryPair["draw|ramp"]);
        var lift = Assert.Single(first.Profile.MeasuredMetrics, metric => metric.Metric == "lift:draw|ramp");
        Assert.Equal(3.6, lift.Value, 6);

        static DeckEntry Entry(string name) => new()
        {
            Name = name,
            NormalizedName = name.ToLowerInvariant(),
            Board = "mainboard",
            Quantity = 1
        };

        Task SeedCreatorAsync(string slug, params DeckEntry[] entries)
        {
            // Why: Both decks must count toward lift while padding leaves the asserted category counts unchanged.
            const int deckSize = 100;
            var roleDeckPadding = Entry("Size Fixture") with { Quantity = deckSize - entries.Length };
            var untaggedEntry = Entry("No Role Fixture") with { Quantity = deckSize };
            return harness.SeedSourceAsync(
                slug,
                slug,
                [
                    new() { Id = "snail-roles", Name = "Roles", Size = deckSize },
                    new() { Id = "snail-untagged", Name = "Untagged", Size = deckSize }
                ],
                [
                    new() { DeckId = "snail-roles", Entries = [.. entries, roleDeckPadding], CardCount = deckSize, ConfidenceMarker = "fixture" },
                    new() { DeckId = "snail-untagged", Entries = [untaggedEntry], CardCount = deckSize, ConfidenceMarker = "fixture" }
                ],
                weightsUncurated: true);
        }
    }

    [Fact]
    public async Task BuildAsync_WeightsUncuratedFlagIsTrue_ForcesAllSampleWeightsToOneRegardlessOfFolderWeights()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await TestHarness.CreateAsync(now);
        await harness.SeedExtractionCorpusAsync(
            BrambleSeedCorpusFixture.CreatorSlug,
            BrambleSeedCorpusFixture.CreatorSlug,
            BrambleSeedCorpusFixture.DeckSummaries,
            BrambleSeedCorpusFixture.Samples,
            weightsUncurated: true);
        await harness.SeedCategoriesAsync();
        await harness.SeedBaselineAsync();

        var builder = harness.CreateBuilder(new FakeCommanderSpellbookService(
            new Dictionary<string, CommanderSpellbookResult?>(StringComparer.Ordinal)));

        var profile = await builder.BuildAsync(BrambleSeedCorpusFixture.CreatorSlug, BrambleSeedCorpusFixture.Platform);

        Assert.All(profile.MeasuredMetrics.Where(metric => !metric.Metric.StartsWith("lift:", StringComparison.Ordinal)), metric =>
            Assert.Equal((double)BrambleSeedCorpusFixture.Samples.Count, metric.Distribution!.EffectiveSampleSize));
    }

    [Fact]
    public async Task BuildAsync_RangeStatedRule_PreservesBandBoundsInFusedTarget()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await TestHarness.CreateAsync(now);
        await harness.SeedExtractionCorpusAsync(
            "builder-fused",
            "builder-fused",
            BrambleSeedCorpusFixture.DeckSummaries,
            BrambleSeedCorpusFixture.Samples);
        await harness.SeedCategoriesAsync();
        await harness.SeedBaselineAsync();
        var statedRule = new StatedRule
        {
            Category = "mana",
            TargetMetric = "land_count",
            TargetValue = null,
            TargetValueMin = 13,
            TargetValueMax = 18,
            Comparator = "range",
            SourceClip = "Play between thirteen and eighteen lands.",
            Confidence = 0.90,
            VideoDateUtc = now.AddDays(-1)
        };
        await harness.ProfileStore.UpsertAsync(new CreatorStyleProfile
        {
            Slug = "builder-fused",
            Platform = BrambleSeedCorpusFixture.Platform,
            MinDecks = 0,
            StatedRules = [statedRule],
            MeasuredMetrics = [],
            FusedTargets = [],
            UpdatedUtc = now
        });

        CreatorStyleProfile profile = await harness.CreateBuilder(new FakeCommanderSpellbookService(
            new Dictionary<string, CommanderSpellbookResult?>(StringComparer.Ordinal))).BuildAsync(
            "builder-fused",
            BrambleSeedCorpusFixture.Platform);

        Assert.Equal([statedRule], profile.StatedRules);
        FusedTarget target = Assert.Single(profile.FusedTargets);
        Assert.Equal("land_count", target.Metric);
        Assert.Equal(13, target.StatedMin);
        Assert.Equal(18, target.StatedMax);
    }

    [Fact]
    public async Task BuildAsync_StatedRulesWithDifferentVideoDates_UsesNewestRuleAsActiveTarget()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await TestHarness.CreateAsync(now);
        await harness.SeedExtractionCorpusAsync(
            "builder-recency",
            "builder-recency",
            BrambleSeedCorpusFixture.DeckSummaries,
            BrambleSeedCorpusFixture.Samples);
        await harness.SeedCategoriesAsync();
        await harness.SeedBaselineAsync();
        var older = new StatedRule
        {
            Category = "mana",
            TargetMetric = "land_count",
            TargetValue = 30,
            Comparator = "gte",
            SourceClip = "Older advice.",
            Confidence = 0.90,
            VideoDateUtc = now.AddDays(-2)
        };
        var newer = new StatedRule
        {
            Category = "mana",
            TargetMetric = "land_count",
            TargetValue = 35,
            Comparator = "gte",
            SourceClip = "Newer advice.",
            Confidence = 0.90,
            VideoDateUtc = now.AddDays(-1)
        };
        await harness.ProfileStore.UpsertAsync(new CreatorStyleProfile
        {
            Slug = "builder-recency",
            Platform = BrambleSeedCorpusFixture.Platform,
            MinDecks = 0,
            StatedRules = [older, newer],
            MeasuredMetrics = [],
            FusedTargets = [],
            UpdatedUtc = now
        });

        CreatorStyleProfile profile = await harness.CreateBuilder(new FakeCommanderSpellbookService(
            new Dictionary<string, CommanderSpellbookResult?>(StringComparer.Ordinal))).BuildAsync(
            "builder-recency", BrambleSeedCorpusFixture.Platform);

        FusedTarget active = Assert.Single(profile.FusedTargets, target => target.Source != "stated-superseded");
        Assert.Equal(35, active.StatedMin);
        Assert.Equal(newer.VideoDateUtc, active.VideoDateUtc);
        Assert.Contains(profile.FusedTargets, target => target.Source == "stated-superseded" && target.StatedMin == 30);
    }

    [Fact]
    public async Task BuildAsync_MultipleDecks_BoundsConcurrentComboLookups()
    {
        // Why (WR-09): BuildComboDensityMetricAsync used to Task.WhenAll every deck's combo lookup
        // with no cap, so a large creator could fan out hundreds of concurrent Scryfall-backed
        // calls. This pins the MaxConcurrentDeckAnalyses bound against the 6-deck Snail corpus.
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await TestHarness.CreateAsync(now);
        await harness.SeedExtractionCorpusAsync(
            BrambleSeedCorpusFixture.CreatorSlug,
            BrambleSeedCorpusFixture.Username,
            BrambleSeedCorpusFixture.DeckSummaries,
            BrambleSeedCorpusFixture.Samples);
        await harness.SeedCategoriesAsync();
        await harness.SeedBaselineAsync();

        var comboService = new ConcurrencyTrackingCommanderSpellbookService();
        var builder = harness.CreateBuilder(comboService);

        await builder.BuildAsync(BrambleSeedCorpusFixture.CreatorSlug, BrambleSeedCorpusFixture.Platform);

        Assert.True(
            comboService.PeakConcurrency <= 4,
            $"Expected combo lookups to be bounded to 4 concurrent callers but observed {comboService.PeakConcurrency}.");
        Assert.True(comboService.PeakConcurrency > 1, "Expected some overlap so the assertion is not trivially true.");
    }

    [Fact]
    public async Task MeasuredStyleProfileBuilder_SnailSeedCorpus_ExtractorInvariants()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await TestHarness.CreateAsync(now);
        await harness.SeedExtractionCorpusAsync(
            BrambleSeedCorpusFixture.CreatorSlug,
            BrambleSeedCorpusFixture.Username,
            BrambleSeedCorpusFixture.DeckSummaries,
            BrambleSeedCorpusFixture.Samples);
        await harness.SeedExtractionCorpusAsync(
            "snail-seed-thin",
            "snail-seed-thin",
            [.. BrambleSeedCorpusFixture.DeckSummaries.Take(4)],
            BrambleSeedCorpusFixture.BelowMinFloorSubset);
        await harness.SeedCategoriesAsync();
        await harness.SeedBaselineAsync();

        var builder = harness.CreateBuilder(new FakeCommanderSpellbookService(new Dictionary<string, CommanderSpellbookResult?>(StringComparer.Ordinal)
        {
            ["snail-seed-current-1"] = new CommanderSpellbookResult(
                [new SpellbookCombo(["Viscera Seer"], ["Loop"], "Loop line")],
                []),
            ["snail-seed-budget-1"] = null
        }));

        var strippedSamples = StapleStripper.StripStaples(
            StapleStripper.FlagNearPrecons(StapleStripper.FilterOversized(BrambleSeedCorpusFixture.Samples)),
            StapleStripper.ComputePersonalStaples(BrambleSeedCorpusFixture.Samples));
        var profile = await builder.BuildAsync(BrambleSeedCorpusFixture.CreatorSlug, BrambleSeedCorpusFixture.Platform);
        var thinProfile = await builder.BuildAsync("snail-seed-thin", BrambleSeedCorpusFixture.Platform);

        Assert.All(strippedSamples, sample =>
        {
            Assert.DoesNotContain(sample.Entries, entry => string.Equals(entry.Name, "Sol Ring", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(sample.Entries, entry => string.Equals(entry.Name, "Command Tower", StringComparison.OrdinalIgnoreCase));
        });

        Assert.All(profile.MeasuredMetrics.Where(metric => !metric.Metric.StartsWith("lift:", StringComparison.Ordinal)), metric =>
        {
            Assert.Equal(BrambleSeedCorpusFixture.Samples.Count, metric.NumDecks);
            Assert.NotNull(metric.Distribution);
            Assert.NotNull(metric.Distribution!.EffectiveSampleSize);
        });

        double staplePairLift = Assert.Single(profile.MeasuredMetrics, metric => metric.Metric == "lift:draw|ramp").Value;
        double discriminatingPairLift = Assert.Single(profile.MeasuredMetrics, metric => metric.Metric == "lift:blink|tokens").Value;
        Assert.True(discriminatingPairLift > staplePairLift);

        Assert.All(profile.MeasuredMetrics.Where(metric => !metric.Metric.StartsWith("lift:", StringComparison.Ordinal)), metric => Assert.Equal(5.0, metric.Distribution!.EffectiveSampleSize));
        Assert.True(thinProfile.InsufficientSample);
    }

    [Fact]
    public async Task BuildAsync_DelegatesToBuildDetailedAsync_ReturningTheSameProfile()
    {
        // Why: BuildAsync must be a one-line delegation to BuildDetailedAsync so the two can never
        // drift. Seed two slugs with byte-identical corpora and compare the profile each entry
        // point produces for its own slug (ignoring the Slug field itself).
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await TestHarness.CreateAsync(now);
        await harness.SeedExtractionCorpusAsync("delegate-direct", "delegate-direct", BrambleSeedCorpusFixture.DeckSummaries, BrambleSeedCorpusFixture.Samples);
        await harness.SeedExtractionCorpusAsync("delegate-detailed", "delegate-detailed", BrambleSeedCorpusFixture.DeckSummaries, BrambleSeedCorpusFixture.Samples);
        await harness.SeedCategoriesAsync();
        await harness.SeedBaselineAsync();
        var builder = harness.CreateBuilder(new FakeCommanderSpellbookService(new Dictionary<string, CommanderSpellbookResult?>(StringComparer.Ordinal)));

        CreatorStyleProfile viaBuildAsync = await builder.BuildAsync("delegate-direct", BrambleSeedCorpusFixture.Platform);
        MeasuredStyleBuildResult viaDetailed = await builder.BuildDetailedAsync("delegate-detailed", BrambleSeedCorpusFixture.Platform);

        Assert.Equal(viaBuildAsync.Platform, viaDetailed.Profile.Platform);
        Assert.Equal(viaBuildAsync.MinDecks, viaDetailed.Profile.MinDecks);
        Assert.Equal(viaBuildAsync.InsufficientSample, viaDetailed.Profile.InsufficientSample);
        Assert.Equal(viaBuildAsync.UpdatedUtc, viaDetailed.Profile.UpdatedUtc);
        Assert.True(viaBuildAsync.MeasuredMetrics.SequenceEqual(viaDetailed.Profile.MeasuredMetrics));
    }

    [Fact]
    public async Task BuildDetailedAsync_ExposesFilteredSamplesAndResolvedCardCategoryMap()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await TestHarness.CreateAsync(now);
        await harness.SeedExtractionCorpusAsync(
            BrambleSeedCorpusFixture.CreatorSlug,
            BrambleSeedCorpusFixture.Username,
            BrambleSeedCorpusFixture.DeckSummaries,
            BrambleSeedCorpusFixture.Samples);
        await harness.SeedCategoriesAsync();
        await harness.SeedBaselineAsync();
        var builder = harness.CreateBuilder(new FakeCommanderSpellbookService(new Dictionary<string, CommanderSpellbookResult?>(StringComparer.Ordinal)));

        MeasuredStyleBuildResult result = await builder.BuildDetailedAsync(BrambleSeedCorpusFixture.CreatorSlug, BrambleSeedCorpusFixture.Platform);

        // FilterOversized-only output: none of the fixture decks exceed the 105-card cap, so every
        // sample survives, and curated staples (Sol Ring) are still present because staple
        // stripping happens after this stage, not before it.
        // Note: SeedSourceAsync rewrites deck ids by substituting "snail" with the slug, so the
        // stored/returned ids carry the slug's own name ("snail-seed-current-1", not
        // "snail-current-1").
        Assert.Equal(BrambleSeedCorpusFixture.Samples.Count, result.Samples.Count);
        var expectedDeckIds = BrambleSeedCorpusFixture.Samples
            .Select(sample => sample.DeckId.Replace("snail", BrambleSeedCorpusFixture.CreatorSlug, StringComparison.Ordinal))
            .OrderBy(id => id, StringComparer.Ordinal);
        Assert.Equal(expectedDeckIds, result.Samples.Select(sample => sample.DeckId).OrderBy(id => id, StringComparer.Ordinal));
        Assert.All(result.Samples, sample =>
            Assert.Contains(sample.Entries, entry => string.Equals(entry.Name, "Sol Ring", StringComparison.OrdinalIgnoreCase)));

        Assert.True(result.CardCategories.TryGetValue("Arcane Signet", out var arcaneSignetCategories));
        Assert.Contains("ramp", arcaneSignetCategories!, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BuildDetailedAsync_ExposesTheExactLoadedBaselineInstance()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await TestHarness.CreateAsync(now);
        await harness.SeedExtractionCorpusAsync(
            BrambleSeedCorpusFixture.CreatorSlug,
            BrambleSeedCorpusFixture.Username,
            BrambleSeedCorpusFixture.DeckSummaries,
            BrambleSeedCorpusFixture.Samples);
        await harness.SeedCategoriesAsync();
        await harness.SeedBaselineAsync();
        var builder = harness.CreateBuilder(new FakeCommanderSpellbookService(new Dictionary<string, CommanderSpellbookResult?>(StringComparer.Ordinal)));

        MeasuredStyleBuildResult result = await builder.BuildDetailedAsync(BrambleSeedCorpusFixture.CreatorSlug, BrambleSeedCorpusFixture.Platform);

        // Distinctive values pinned to the SeedBaselineAsync fixture (10 processed decks; "ramp"
        // appears on baseline-1/2/3/4/7 = 5 of them) so this fails if the field is wired to a
        // default/empty baseline or to some other query's result instead of the real load.
        Assert.Equal(10, result.Baseline.TotalDecks);
        Assert.True(result.Baseline.DecksWithCategory.TryGetValue("ramp", out var rampDeckCount));
        Assert.Equal(5, rampDeckCount);
    }

    [Fact]
    public async Task BuildDetailedAsync_RunsComboDensityThenKarstenMetricsSequentially_NeverConcurrently()
    {
        // Why (WR-03 regression guard): asserts an OBSERVABLE sequencing fact via blocking/tracking
        // test doubles, not just the WR-03 comment's presence — a Task.WhenAll-style concurrent
        // start over both metric builds must fail this fact even if the comment text survives.
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await TestHarness.CreateAsync(now);
        await harness.SeedExtractionCorpusAsync(
            BrambleSeedCorpusFixture.CreatorSlug,
            BrambleSeedCorpusFixture.Username,
            BrambleSeedCorpusFixture.DeckSummaries,
            BrambleSeedCorpusFixture.Samples);
        await harness.SeedCategoriesAsync();
        await harness.SeedBaselineAsync();

        var log = new List<string>();
        var lockObject = new object();
        var comboService = new SequencingTrackingCommanderSpellbookService(log, lockObject);
        var scryfallResolver = new SequencingTrackingScryfallCardResolver(log, lockObject, TestHarness.BuildScryfallCardMap());
        var builder = harness.CreateBuilder(comboService, scryfallResolverOverride: scryfallResolver);

        await builder.BuildDetailedAsync(BrambleSeedCorpusFixture.CreatorSlug, BrambleSeedCorpusFixture.Platform);

        Assert.Contains("combo", log);
        Assert.Contains("karsten", log);
        int lastComboIndex = log.LastIndexOf("combo");
        int firstKarstenIndex = log.IndexOf("karsten");
        Assert.True(
            firstKarstenIndex > lastComboIndex,
            $"Expected every combo-density call to complete before the first Karsten call started, " +
            $"but observed order [{string.Join(", ", log)}] (last combo at {lastComboIndex}, first karsten at {firstKarstenIndex}).");
    }

    [Fact]
    public async Task BuildAsync_AndBuildDetailedAsync_WhenBaselineLoadThrows_PropagateSameExceptionAndPersistNoProfile()
    {
        // Why: a reintroduced catch-and-continue path around the baseline load (substituting an
        // empty/default baseline, as the source branch did) must fail this fact.
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await TestHarness.CreateAsync(now);
        await harness.SeedExtractionCorpusAsync("throws-direct", "throws-direct", BrambleSeedCorpusFixture.DeckSummaries, BrambleSeedCorpusFixture.Samples);
        await harness.SeedExtractionCorpusAsync("throws-detailed", "throws-detailed", BrambleSeedCorpusFixture.DeckSummaries, BrambleSeedCorpusFixture.Samples);
        await harness.SeedCategoriesAsync();

        // Deliberately corrupt (not merely missing) so this fails the same way in every
        // environment, regardless of filesystem permissions: SQLite refuses to open a non-empty
        // file that isn't a valid database, independent of OS write access.
        string corruptDatabasePath = Path.Combine(harness.Directory, "corrupt-baseline.sqlite");
        await File.WriteAllTextAsync(corruptDatabasePath, "deliberately not a sqlite database");
        var throwingBaselineRepository = new CategoryKnowledgeRepository(corruptDatabasePath);

        var builder = harness.CreateBuilder(
            new FakeCommanderSpellbookService(new Dictionary<string, CommanderSpellbookResult?>(StringComparer.Ordinal)),
            baselineRepositoryOverride: throwingBaselineRepository);

        await Assert.ThrowsAnyAsync<Exception>(() => builder.BuildAsync("throws-direct", BrambleSeedCorpusFixture.Platform));
        await Assert.ThrowsAnyAsync<Exception>(() => builder.BuildDetailedAsync("throws-detailed", BrambleSeedCorpusFixture.Platform));

        Assert.Null(await harness.ProfileStore.GetBySlugAsync("throws-direct"));
        Assert.Null(await harness.ProfileStore.GetBySlugAsync("throws-detailed"));
    }

    /// <summary>Verifies that detailed measurement uses cached decks without refreshing the source.</summary>
    [Fact]
    public async Task BuildDetailedFromCacheAsync_DoesNotCrawl()
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await TestHarness.CreateAsync(now);
        var slug = BrambleSeedCorpusFixture.CreatorSlug;
        var platform = BrambleSeedCorpusFixture.Platform;
        var username = BrambleSeedCorpusFixture.Username;
        await harness.SeedSourceAsync(slug, username, [], []);
        await harness.SeedCategoriesAsync();
        await harness.SeedBaselineAsync();
        var sample = PadCurationDeck(BrambleSeedCorpusFixture.Samples[0]);
        // Why: A crawl would prune this deck because the upstream fixture lists no decks.
        Assert.True(await harness.CacheStore.UpsertForAccountAsync(new CreatorDeckCacheEntry
        {
            CreatorSlug = slug,
            Platform = platform,
            DeckId = sample.DeckId,
            ContentHash = "cached-hash",
            Size = sample.CardCount,
            ConfidenceMarker = "cached",
            Entries = sample.Entries,
            CachedUtc = now
        }, username));
        var builder = harness.CreateBuilder(new FakeCommanderSpellbookService(new Dictionary<string, CommanderSpellbookResult?>(StringComparer.Ordinal)));

        var result = await builder.BuildDetailedFromCacheAsync(slug, platform);

        Assert.Equal(sample.DeckId, Assert.Single(result.Samples).DeckId);
        Assert.NotNull(await harness.ProfileStore.GetBySlugAsync(slug));
        Assert.Null((await harness.SourceStore.GetBySlugAsync(slug))!.LastCrawledUtc);
        Assert.Null(Assert.Single(await harness.SourceStore.ListAccountsAsync(slug)).LastCrawledUtc);
    }

    private static async Task<TestHarness> CreateCurationHarnessAsync(
        IReadOnlyList<ArchidektDeckSummary>? summaries = null, int budgetDeckSize = 100, int nearDuplicateDeckSize = 100)
    {
        var now = new DateTimeOffset(2026, 7, 11, 12, 0, 0, TimeSpan.Zero);
        var harness = await TestHarness.CreateAsync(now);
        try
        {
            var samplesById = BrambleSeedCorpusFixture.Samples
                .Select(sample => PadCurationDeck(sample, sample.DeckId switch
                {
                    "snail-budget-1" => budgetDeckSize,
                    "snail-secondary-2" => nearDuplicateDeckSize,
                    _ => 100
                }))
                .ToDictionary(sample => sample.DeckId, StringComparer.Ordinal);
            ArchidektDeckSummary[] paddedSummaries = (summaries ?? BrambleSeedCorpusFixture.DeckSummaries)
                .Select(summary => summary with { Size = samplesById[summary.Id].CardCount })
                .ToArray();
            await harness.SeedSourceAsync(CurationSlug, CurationSlug, paddedSummaries, samplesById.Values.ToArray());
            await harness.SeedCategoriesAsync();
            await harness.SeedBaselineAsync();
            return harness;
        }
        catch
        {
            await harness.DisposeAsync();
            throw;
        }
    }

    private static CreatorDeckSample PadCurationDeck(CreatorDeckSample sample, int cardCount = 100)
    {
        // Why: Ten singleton fillers bring each deck to the twenty-name Jaccard floor. The matched pair
        // shares nine original names and ten fillers, scoring 19/21. Every other pair scores at most 6/34.
        string fillerDeckId = sample.DeckId == "snail-secondary-2" ? "snail-current-1" : sample.DeckId;
        IEnumerable<DeckEntry> fillers = Enumerable.Range(1, 10).Select(number =>
        {
            string name = $"Curation Filler {fillerDeckId} {number}";
            return new DeckEntry
            {
                Name = name,
                NormalizedName = name.ToLowerInvariant(),
                Quantity = 1,
                Board = "mainboard"
            };
        });
        DeckEntry[] entries = [.. sample.Entries, .. fillers];
        // Why: Adjust quantities to reach the target size while preserving the Jaccard name sets.
        int lastOriginalIndex = sample.Entries.Count - 1;
        DeckEntry land = entries[lastOriginalIndex];
        entries[lastOriginalIndex] = land with { Quantity = land.Quantity + cardCount - entries.Sum(entry => entry.Quantity) };
        return sample with { Entries = entries, CardCount = cardCount };
    }

    private static MeasuredStyleProfileBuilder CreateCurationBuilder(
        TestHarness harness, IScryfallCardResolver? scryfallResolver = null)
    {
        var comboService = new FakeCommanderSpellbookService(new Dictionary<string, CommanderSpellbookResult?>(StringComparer.Ordinal)
        {
            ["builder-general-current-1"] = new CommanderSpellbookResult(
                [new SpellbookCombo(["Viscera Seer"], ["Loop"], "Loop line")],
                [])
        });
        return harness.CreateBuilder(comboService, scryfallResolverOverride: scryfallResolver);
    }

    private sealed class SequencingTrackingCommanderSpellbookService(List<string> log, object lockObject) : ICommanderSpellbookService
    {
        public async Task<CommanderSpellbookResult?> FindCombosAsync(IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken)
        {
            lock (lockObject)
            {
                log.Add("combo");
            }

            // Why: a short delay widens the window in which a wrongly-concurrent implementation
            // would interleave a "karsten" log entry before every "combo" entry completes.
            await Task.Delay(TimeSpan.FromMilliseconds(15), cancellationToken).ConfigureAwait(false);
            return null;
        }
    }

    private sealed class SequencingTrackingScryfallCardResolver(
        List<string> log,
        object lockObject,
        IReadOnlyDictionary<string, ScryfallCard> cardsByName) : IScryfallCardResolver
    {
        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted = null)
        {
            lock (lockObject)
            {
                log.Add("karsten");
            }

            return Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = HttpStatusCode.OK,
                Data = new ScryfallCollectionResponse([.. cardsByName.Values], null)
            });
        }

        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => Task.FromResult(cardsByName.TryGetValue(cardName, out var card) ? card : null);

        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => SearchFallbackCardAsync(cardName, cancellationToken);

        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken)
            => SearchFallbackCardAsync(cardName, cancellationToken);
    }

    private sealed class TestHarness(
        string directory,
        CreatorProfileSourceStore sourceStore,
        CreatorDeckCacheStore cacheStore,
        CreatorStyleProfileStore profileStore,
        CategoryKnowledgeRepository categoryKnowledgeRepository,
        DateTimeOffset now) : IAsyncDisposable
    {
        private readonly Dictionary<string, IReadOnlyList<ArchidektDeckSummary>> _deckSummariesByUsername = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<DeckEntry>> _decksById = new(StringComparer.Ordinal);

        public string Directory { get; } = directory;

        public DateTimeOffset Now { get; } = now;

        public CreatorProfileSourceStore SourceStore { get; } = sourceStore;

        public CreatorDeckCacheStore CacheStore { get; } = cacheStore;

        public CreatorStyleProfileStore ProfileStore { get; } = profileStore;

        public CategoryKnowledgeRepository CategoryKnowledgeRepository { get; } = categoryKnowledgeRepository;

        public static Task<TestHarness> CreateAsync(DateTimeOffset now)
        {
            var directory = Path.Combine(Path.GetTempPath(), "deckflow-95-07-tests", Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            var creatorDb = Path.Combine(directory, "creator-style.sqlite");
            var knowledgeDb = Path.Combine(directory, "category-knowledge.sqlite");
            return Task.FromResult(new TestHarness(
                directory,
                new CreatorProfileSourceStore(creatorDb),
                new CreatorDeckCacheStore(creatorDb),
                new CreatorStyleProfileStore(creatorDb),
                new CategoryKnowledgeRepository(RelationalDatabaseConnection.FromSqlitePath(knowledgeDb)),
                now));
        }

        public async Task SeedSourceAsync(
            string slug,
            string username,
            IReadOnlyList<ArchidektDeckSummary> summaries,
            IReadOnlyList<CreatorDeckSample> samples,
            bool weightsUncurated = false)
        {
            _deckSummariesByUsername[username] = [.. summaries.Select(summary => summary with { Id = summary.Id.Replace("snail", slug, StringComparison.Ordinal) })];

            foreach (CreatorDeckSample sample in samples)
            {
                string deckId = sample.DeckId.Replace("snail", slug, StringComparison.Ordinal);
                _decksById[deckId] = [.. sample.Entries];
            }

            await SourceStore.UpsertAsync(new CreatorProfileSource
            {
                Slug = slug,
                Platform = BrambleSeedCorpusFixture.Platform,
                ProfileUsername = username,
                FolderWeights = BrambleSeedCorpusFixture.FolderWeights,
                WeightsUncurated = weightsUncurated,
                UpdatedUtc = Now
            });
        }

        public async Task SeedCategoriesAsync()
        {
            foreach ((string cardName, IReadOnlyList<string> categories) in CardCategoryMap)
            {
                await CategoryKnowledgeRepository.PersistObservedCategoriesAsync("fixture-categories", cardName, categories);
            }
        }

        public async Task SeedBaselineAsync()
        {
            await SeedProcessedDeckAsync("baseline-1", "Commander One", ["ramp", "draw"]);
            await SeedProcessedDeckAsync("baseline-2", "Commander Two", ["ramp", "draw"]);
            await SeedProcessedDeckAsync("baseline-3", "Commander Three", ["ramp", "removal"]);
            await SeedProcessedDeckAsync("baseline-4", "Commander Four", ["ramp", "removal"]);
            await SeedProcessedDeckAsync("baseline-5", "Commander Five", ["draw", "removal"]);
            await SeedProcessedDeckAsync("baseline-6", "Commander Six", ["blink", "tokens"]);
            await SeedProcessedDeckAsync("baseline-7", "Commander Seven", ["ramp"]);
            await SeedProcessedDeckAsync("baseline-8", "Commander Eight", ["draw"]);
            await SeedProcessedDeckAsync("baseline-9", "Commander Nine", ["blink"]);
            await SeedProcessedDeckAsync("baseline-10", "Commander Ten", ["tokens"]);
        }

        /// <summary>Seeds the abbreviated extraction corpus with owner inclusion for its decks.</summary>
        public async Task SeedExtractionCorpusAsync(
            string slug,
            string username,
            IReadOnlyList<ArchidektDeckSummary> summaries,
            IReadOnlyList<CreatorDeckSample> samples,
            bool weightsUncurated = false)
        {
            await SeedSourceAsync(slug, username, summaries, samples, weightsUncurated);
            // Why: The extraction baselines depend on the original quantities of this intentionally abbreviated corpus.
            await CreateCrawler().CrawlAsync(slug);
            foreach (CreatorDeckCacheEntry deck in await CacheStore.GetByCreatorAsync(slug))
            {
                Assert.True(await CacheStore.SetIncludedOverrideAsync(slug, deck.DeckId, true));
            }
        }

        private CreatorProfileDeckCrawler CreateCrawler()
        {
            var ownerClient = new FakeOwnerClient(_deckSummariesByUsername);
            var importer = new FakeDeckImporter(_decksById);
            var moxfieldOwnerClient = new ThrowingMoxfieldOwnerClient();
            var moxfieldImporter = new ThrowingMoxfieldDeckImporter();
            var moxfieldPacer = new MoxfieldRequestPacer(TimeSpan.Zero);
            return new CreatorProfileDeckCrawler(
                ownerClient,
                importer,
                moxfieldOwnerClient,
                moxfieldImporter,
                moxfieldPacer,
                SourceStore,
                CacheStore,
                CacheStore,
                freshnessWindow: TimeSpan.Zero,
                nowUtc: () => Now);
        }

        public MeasuredStyleProfileBuilder CreateBuilder(
            ICommanderSpellbookService comboService,
            CategoryKnowledgeRepository? baselineRepositoryOverride = null,
            IScryfallCardResolver? scryfallResolverOverride = null,
            CreatorStyleOptions? styleOptions = null)
        {
            var tagger = new FakeTaggerLookupService(new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["Bident of Thassa"] = ["draw"],
                ["Reconnaissance Mission"] = ["draw"],
                ["Young Pyromancer"] = ["tokens"]
            });
            var resolver = new CreatorDeckCategoryResolver(
                CategoryKnowledgeRepository,
                tagger,
                options: styleOptions is null ? null : Microsoft.Extensions.Options.Options.Create(styleOptions));
            var scryfallResolver = scryfallResolverOverride ?? new FakeScryfallCardResolver(BuildScryfallCardMap());

            return new MeasuredStyleProfileBuilder(
                CreateCrawler(),
                resolver,
                baselineRepositoryOverride ?? CategoryKnowledgeRepository,
                comboService,
                scryfallResolver,
                ProfileStore,
                SourceStore,
                CacheStore,
                CacheStore,
                nowUtc: () => Now,
                logger: null);
        }

        public async ValueTask DisposeAsync()
        {
            if (System.IO.Directory.Exists(Directory))
            {
                foreach (var path in System.IO.Directory.EnumerateFiles(Directory, "*.sqlite", SearchOption.AllDirectories))
                {
                    ClearPool(path);
                }
            }
            try
            {
                if (System.IO.Directory.Exists(Directory))
                {
                    System.IO.Directory.Delete(Directory, recursive: true);
                }
            }
            catch
            {
            }

            await ValueTask.CompletedTask;
        }

        private async Task SeedProcessedDeckAsync(string deckId, string commanderName, IReadOnlyList<string> categories)
        {
            await CategoryKnowledgeRepository.AddDeckIdsAsync([deckId]);
            await CategoryKnowledgeRepository.MarkDeckProcessedAsync(deckId, commanderName);
            for (var index = 0; index < categories.Count; index++)
            {
                string category = categories[index];
                await CategoryKnowledgeRepository.PersistObservedCategoriesAsync(
                    $"archidekt_live:{deckId}",
                    $"{deckId}-card-{index}",
                    [category]);
            }
        }

        internal static Dictionary<string, ScryfallCard> BuildScryfallCardMap()
        {
            var cards = new Dictionary<string, ScryfallCard>(StringComparer.OrdinalIgnoreCase);
            foreach (CreatorDeckSample sample in BrambleSeedCorpusFixture.Samples)
            {
                foreach (DeckEntry entry in sample.Entries)
                {
                    if (!cards.ContainsKey(entry.Name))
                    {
                        cards[entry.Name] = CreateScryfallCard(entry.Name);
                    }
                }
            }

            return cards;
        }
    }

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> CardCategoryMap =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Arcane Signet"] = ["ramp"],
            ["Skullclamp"] = ["draw"],
            ["Viscera Seer"] = ["sacrifice"],
            ["Lingering Souls"] = ["tokens"],
            ["Swords to Plowshares"] = ["removal"],
            ["Rhystic Study"] = ["draw"],
            ["Restoration Angel"] = ["blink"],
            ["Ephemerate"] = ["blink"],
            ["Eternal Witness"] = ["value"],
            ["Satyr Wayfinder"] = ["value"],
            ["Cultivate"] = ["ramp"],
            ["Village Rites"] = ["draw", "sacrifice"],
            ["Fellwar Stone"] = ["ramp"],
            ["Defiant Strike"] = ["draw"],
            ["Young Pyromancer"] = ["tokens"],
            ["Bident of Thassa"] = ["draw"],
            ["Reconnaissance Mission"] = ["draw"]
        };

    private static ScryfallCard CreateScryfallCard(string name)
    {
        bool isLand = name is "Command Tower" or "Plains" or "Swamp" or "Island" or "Forest" or "Mountain";
        string manaCost = name switch
        {
            "Sol Ring" => "{1}",
            "Arcane Signet" => "{2}",
            "Skullclamp" => "{1}",
            "Viscera Seer" => "{B}",
            "Lingering Souls" => "{2}{W}",
            "Swords to Plowshares" => "{W}",
            "Rhystic Study" => "{2}{U}",
            "Restoration Angel" => "{3}{W}",
            "Ephemerate" => "{W}",
            "Eternal Witness" => "{1}{G}{G}",
            "Satyr Wayfinder" => "{1}{G}",
            "Cultivate" => "{2}{G}",
            "Village Rites" => "{B}",
            "Fellwar Stone" => "{2}",
            "Defiant Strike" => "{W}",
            "Young Pyromancer" => "{1}{R}",
            "Bident of Thassa" => "{2}{U}{U}",
            "Reconnaissance Mission" => "{2}{U}{U}",
            _ when isLand => null!,
            _ => "{3}"
        };

        string typeLine = isLand
            ? "Basic Land"
            : name switch
            {
                "Sol Ring" or "Arcane Signet" or "Skullclamp" or "Fellwar Stone" or "Bident of Thassa" => "Artifact",
                "Rhystic Study" or "Reconnaissance Mission" or "Lingering Souls" => "Enchantment",
                "Restoration Angel" or "Eternal Witness" or "Satyr Wayfinder" or "Young Pyromancer" or "Viscera Seer" => "Creature",
                _ => "Instant"
            };

        return new ScryfallCard(
            Name: name,
            ManaCost: isLand ? null : manaCost,
            TypeLine: typeLine,
            OracleText: isLand ? "{T}: Add mana." : "Fixture text.",
            Power: null,
            Toughness: null,
            Keywords: null,
            ColorIdentity: null,
            SetCode: "tst",
            SetName: "Test Set",
            CollectorNumber: Math.Abs(name.GetHashCode(StringComparison.Ordinal)).ToString(),
            CardFaces: null,
            Id: null,
            Layout: null,
            ReleasedAt: null,
            Cmc: isLand ? 0 : CountManaValue(manaCost),
            ProducedMana: isLand ? ["W"] : null,
            Rarity: "common");
    }

    private static double CountManaValue(string manaCost)
    {
        return manaCost.Count(character => character == '{');
    }

    private sealed class ThrowingMoxfieldOwnerClient : IMoxfieldOwnerClient
    {
        public Task<MoxfieldDeckListResult> ListDeckSummariesAsync(string username, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Moxfield must not be called for the Archidekt fixture.");
    }

    private sealed class ThrowingMoxfieldDeckImporter : IMoxfieldDeckImporter
    {
        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Moxfield must not be called for the Archidekt fixture.");

        public Task<MoxfieldImportResult> ImportWithSourceAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Moxfield must not be called for the Archidekt fixture.");
    }

    private sealed class FakeOwnerClient(IReadOnlyDictionary<string, IReadOnlyList<ArchidektDeckSummary>> summariesByUsername) : IArchidektOwnerClient
    {
        public Task<string?> ResolveUsernameAsync(string usernameOrUrl, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(usernameOrUrl);

        public Task<ArchidektDeckListResult> ListDeckSummariesAsync(string ownerUsername, CancellationToken cancellationToken = default)
            => Task.FromResult(new ArchidektDeckListResult
            {
                Decks = summariesByUsername.TryGetValue(ownerUsername, out var summaries)
                    ? summaries
                    : [],
                HasUpstreamFailure = false
            });
    }

    private sealed class FakeDeckImporter(IReadOnlyDictionary<string, List<DeckEntry>> decksById) : IArchidektDeckImporter
    {
        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken ct = default)
        {
            if (!decksById.TryGetValue(urlOrDeckId, out var entries))
            {
                throw new InvalidOperationException($"Missing fake deck for {urlOrDeckId}.");
            }

            return Task.FromResult(entries);
        }
    }

    private sealed class FakeTaggerLookupService(IReadOnlyDictionary<string, IReadOnlyList<string>> tagsByCardName) : IScryfallTaggerLookupService
    {
        public Task<IReadOnlyList<string>> LookupOracleTagsAsync(string cardName, CancellationToken cancellationToken = default)
            => Task.FromResult(tagsByCardName.TryGetValue(cardName, out var tags) ? tags : []);
    }

    private sealed class NoComboCommanderSpellbookService : ICommanderSpellbookService
    {
        public Task<CommanderSpellbookResult?> FindCombosAsync(IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken)
        {
            return Task.FromResult<CommanderSpellbookResult?>(null);
        }
    }

    private sealed class FakeCommanderSpellbookService(IReadOnlyDictionary<string, CommanderSpellbookResult?> resultsByDeckId) : ICommanderSpellbookService
    {
        public Task<CommanderSpellbookResult?> FindCombosAsync(IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken)
        {
            DeckEntry? commander = entries.FirstOrDefault(entry => entry.Board == "commander");
            if (commander is null)
            {
                return Task.FromResult<CommanderSpellbookResult?>(null);
            }

            string deckId = commander.Name switch
            {
                "Teysa Karlov" when entries.Any(entry => entry.Name == "Village Rites") => "snail-seed-secondary-2",
                "Teysa Karlov" => "builder-general-current-1",
                "Brago, King Eternal" => "builder-general-current-2",
                "Feather, the Redeemed" => "snail-seed-budget-1",
                _ => commander.Name
            };

            return Task.FromResult(resultsByDeckId.TryGetValue(deckId, out var result) ? result : null);
        }
    }

    private sealed class ConcurrencyTrackingCommanderSpellbookService : ICommanderSpellbookService
    {
        private readonly object _lock = new();
        private int _current;
        private int _peak;

        public int PeakConcurrency
        {
            get
            {
                lock (_lock)
                {
                    return _peak;
                }
            }
        }

        public async Task<CommanderSpellbookResult?> FindCombosAsync(IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                _current++;
                if (_current > _peak)
                {
                    _peak = _current;
                }
            }

            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20), cancellationToken).ConfigureAwait(false);
                return null;
            }
            finally
            {
                lock (_lock)
                {
                    _current--;
                }
            }
        }
    }

    private sealed class FakeScryfallCardResolver(IReadOnlyDictionary<string, ScryfallCard> cardsByName) : IScryfallCardResolver
    {
        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted = null)
            => Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = HttpStatusCode.OK,
                Data = new ScryfallCollectionResponse([.. cardsByName.Values], null)
            });

        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => Task.FromResult(cardsByName.TryGetValue(cardName, out var card) ? card : null);

        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => SearchFallbackCardAsync(cardName, cancellationToken);

        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken)
            => SearchFallbackCardAsync(cardName, cancellationToken);
    }
}
