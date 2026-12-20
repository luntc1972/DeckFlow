using System.Net;
using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.MeasuredStyleExtraction;
using DeckFlow.Core.Knowledge.ProfileFusion;
using DeckFlow.Core.Knowledge.StatedRulesExtraction;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Manabase;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RestSharp;

namespace DeckFlow.Studio.Services.CreatorStyle;

/// <summary>
/// Orchestrates creator measured-style extraction and persistence.
/// </summary>
public sealed class MeasuredStyleProfileBuilder
{
    private const int MaxLiftMetrics = 25;

    // Why: bounds per-creator combo/manabase fan-out (up to ArchidektOwnerClient.MaxDecks = 500
    // decks) so a large creator cannot launch hundreds of concurrent Scryfall-backed analyses on
    // the 512MB Render tier; each caller still funnels through the process-wide ScryfallThrottle,
    // this just caps how many are queued behind it at once.
    private const int MaxConcurrentDeckAnalyses = 4;
    private static readonly HashSet<string> AnalyzedBoards = new(StringComparer.OrdinalIgnoreCase)
    {
        "mainboard",
        "commander"
    };

    private readonly CreatorProfileDeckCrawler _deckCrawler;
    private readonly CreatorDeckCategoryResolver _categoryResolver;
    private readonly CategoryKnowledgeRepository _categoryKnowledgeRepository;
    private readonly ICommanderSpellbookService _commanderSpellbookService;
    private readonly IScryfallCardResolver _scryfallCardResolver;
    private readonly ICreatorStyleProfileStore _profileStore;
    private readonly ICreatorProfileSourceStore _profileSourceStore;
    private readonly ICreatorDeckCacheStore _deckCacheStore;
    private readonly ICreatorDeckCurationStore _curationStore;
    private readonly ILogger<MeasuredStyleProfileBuilder> _logger;
    private readonly Func<DateTimeOffset> _nowUtc;

    /// <summary>
    /// Creates a measured-style profile builder.
    /// </summary>
    public MeasuredStyleProfileBuilder(
        CreatorProfileDeckCrawler deckCrawler,
        CreatorDeckCategoryResolver categoryResolver,
        CategoryKnowledgeRepository categoryKnowledgeRepository,
        ICommanderSpellbookService commanderSpellbookService,
        IScryfallCardResolver scryfallCardResolver,
        ICreatorStyleProfileStore profileStore,
        ICreatorProfileSourceStore profileSourceStore,
        ICreatorDeckCacheStore deckCacheStore,
        ICreatorDeckCurationStore curationStore,
        ILogger<MeasuredStyleProfileBuilder>? logger = null)
        : this(
            deckCrawler,
            categoryResolver,
            categoryKnowledgeRepository,
            commanderSpellbookService,
            scryfallCardResolver,
            profileStore,
            profileSourceStore,
            deckCacheStore,
            curationStore,
            logger,
            null)
    {
    }

    internal MeasuredStyleProfileBuilder(
        CreatorProfileDeckCrawler deckCrawler,
        CreatorDeckCategoryResolver categoryResolver,
        CategoryKnowledgeRepository categoryKnowledgeRepository,
        ICommanderSpellbookService commanderSpellbookService,
        IScryfallCardResolver scryfallCardResolver,
        ICreatorStyleProfileStore profileStore,
        ICreatorProfileSourceStore profileSourceStore,
        ICreatorDeckCacheStore deckCacheStore,
        ICreatorDeckCurationStore curationStore,
        ILogger<MeasuredStyleProfileBuilder>? logger,
        Func<DateTimeOffset>? nowUtc)
    {
        ArgumentNullException.ThrowIfNull(deckCrawler);
        ArgumentNullException.ThrowIfNull(categoryResolver);
        ArgumentNullException.ThrowIfNull(categoryKnowledgeRepository);
        ArgumentNullException.ThrowIfNull(commanderSpellbookService);
        ArgumentNullException.ThrowIfNull(scryfallCardResolver);
        ArgumentNullException.ThrowIfNull(profileStore);
        ArgumentNullException.ThrowIfNull(profileSourceStore);
        ArgumentNullException.ThrowIfNull(deckCacheStore);
        ArgumentNullException.ThrowIfNull(curationStore);
        _deckCrawler = deckCrawler;
        _categoryResolver = categoryResolver;
        _categoryKnowledgeRepository = categoryKnowledgeRepository;
        _commanderSpellbookService = commanderSpellbookService;
        _scryfallCardResolver = scryfallCardResolver;
        _profileStore = profileStore;
        _profileSourceStore = profileSourceStore;
        _deckCacheStore = deckCacheStore;
        _curationStore = curationStore;
        _logger = logger ?? NullLogger<MeasuredStyleProfileBuilder>.Instance;
        _nowUtc = nowUtc ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Builds and persists a measured creator style profile for the supplied creator slug.
    /// </summary>
    /// <param name="creatorSlug">Creator slug.</param>
    /// <param name="platform">Creator platform identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The persisted measured creator style profile.</returns>
    public async Task<CreatorStyleProfile> BuildAsync(
        string creatorSlug,
        string platform,
        CancellationToken cancellationToken = default)
    {
        MeasuredStyleBuildResult result = await BuildDetailedAsync(creatorSlug, platform, cancellationToken).ConfigureAwait(false);
        return result.Profile;
    }

    /// <summary>
    /// Builds and persists a measured creator style profile for the supplied creator slug, and
    /// additionally returns the crawl-derived inputs the profile was computed from.
    /// </summary>
    /// <param name="creatorSlug">Creator slug.</param>
    /// <param name="platform">Creator platform identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The persisted profile together with its samples, card categories, and baseline.</returns>
    public async Task<MeasuredStyleBuildResult> BuildDetailedAsync(
        string creatorSlug,
        string platform,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(creatorSlug);
        ArgumentException.ThrowIfNullOrWhiteSpace(platform);

        IReadOnlyList<CreatorDeckSample> crawledSamples = await _deckCrawler
            .CrawlAsync(creatorSlug, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return await MeasureAsync(creatorSlug, platform, crawledSamples, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Measures and persists a profile from cached decks without listing or importing decks.</summary>
    /// <param name="creatorSlug">Creator slug.</param>
    /// <param name="platform">Creator platform identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The persisted profile together with its samples, card categories, and baseline.</returns>
    public async Task<MeasuredStyleBuildResult> BuildDetailedFromCacheAsync(
        string creatorSlug,
        string platform,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(creatorSlug);
        ArgumentException.ThrowIfNullOrWhiteSpace(platform);

        // Why: Account removal has already updated the cache, so it can be measured without refreshing listings.
        IReadOnlyList<CreatorDeckSample> cachedSamples = await _deckCrawler
            .ServeCachedAsync(creatorSlug, cancellationToken)
            .ConfigureAwait(false);

        return await MeasureAsync(creatorSlug, platform, cachedSamples, cancellationToken).ConfigureAwait(false);
    }

    private async Task<MeasuredStyleBuildResult> MeasureAsync(
        string creatorSlug,
        string platform,
        IReadOnlyList<CreatorDeckSample> samples,
        CancellationToken cancellationToken = default)
    {
        // Why: Crawl and cache can return different orders, but must mark the same later near-precon.
        IReadOnlyList<CreatorDeckSample> filteredSamples = StapleStripper.FilterOversized(samples)
            .OrderBy(sample => sample.Platform, StringComparer.Ordinal)
            .ThenBy(sample => sample.DeckId, StringComparer.Ordinal)
            .ToArray();
        IReadOnlyList<CreatorDeckCacheEntry> cacheEntries = await _deckCacheStore
            .GetByCreatorAsync(creatorSlug, cancellationToken)
            .ConfigureAwait(false);
        HashSet<(string? Platform, string DeckId)> cachedDecks = cacheEntries
            .Where(entry => entry.Platform is not null)
            .Select(entry => (entry.Platform, entry.DeckId))
            .ToHashSet();
        (IReadOnlyList<CreatorDeckSample> countedSamples, IReadOnlyList<string> excludedDeckIds) =
            await ApplyDeckSelectionAsync(creatorSlug, filteredSamples, cachedDecks, cancellationToken).ConfigureAwait(false);

        IReadOnlyDictionary<string, IReadOnlyList<string>> cardCategories = await _categoryResolver
            .ResolveAsync(countedSamples, cancellationToken)
            .ConfigureAwait(false);
        IReadOnlySet<string> personalStaples = StapleStripper.ComputePersonalStaples(countedSamples);
        IReadOnlyList<CreatorDeckSample> strippedSamples = StapleStripper.StripStaples(countedSamples, personalStaples);
        CreatorProfileSource? profileSource = await _profileSourceStore.GetBySlugAsync(creatorSlug, cancellationToken).ConfigureAwait(false);
        // Why (CR-03): use the persisted flag, matching CreatorProfileDeckCrawler, rather than derive it from sample weights.
        bool weightsUncurated = profileSource?.WeightsUncurated ?? true;
        IReadOnlyDictionary<int, double> folderWeights = BuildFolderWeights(countedSamples);
        IReadOnlyList<CreatorDeckSample> weightedSamples = FolderWeighting.ApplyWeights(
            strippedSamples,
            folderWeights,
            weightsUncurated: weightsUncurated);
        IReadOnlyList<double> sampleWeights = weightedSamples.Select(sample => sample.FolderWeight).ToArray();
        IReadOnlyList<CreatorDeckSample> unstrippedWeightedSamples = FolderWeighting.ApplyWeights(
            countedSamples,
            folderWeights,
            weightsUncurated: weightsUncurated);
        IReadOnlyList<double> unstrippedSampleWeights = unstrippedWeightedSamples.Select(sample => sample.FolderWeight).ToArray();

        int rawDeckCount = FolderWeighting.RawDeckCount(weightedSamples);
        double effectiveSampleSize = FolderWeighting.EffectiveSampleSize(weightedSamples);
        int unstrippedRawDeckCount = FolderWeighting.RawDeckCount(unstrippedWeightedSamples);
        double unstrippedEffectiveSampleSize = FolderWeighting.EffectiveSampleSize(unstrippedWeightedSamples);
        GlobalCategoryBaseline baseline = await (_categoryResolver.UsesDeckCategoryLabels
            ? _categoryKnowledgeRepository.GetBoardAwareGlobalCategoryBaselineAsync(CreatorMainDeck.Boards, cancellationToken)
            : _categoryKnowledgeRepository.GetGlobalCategoryBaselineAsync(cancellationToken))
            .ConfigureAwait(false);

        var deckMetrics = new List<(string Platform, string DeckId, string Metric, double Value)>();
        void CaptureDeckMetric(IReadOnlyList<CreatorDeckSample> metricSamples, string metric, IReadOnlyList<double> values)
        {
            for (int index = 0; index < metricSamples.Count; index++)
            {
                CreatorDeckSample sample = metricSamples[index];
                // Why: A cross-platform collision can be measured without owning the matching cache row.
                if (sample.Platform is string samplePlatform && cachedDecks.Contains((samplePlatform, sample.DeckId)))
                {
                    deckMetrics.Add((samplePlatform, sample.DeckId, metric, values[index]));
                }
            }
        }

        List<MeasuredMetric> metrics = BuildCategoryMetrics(
            weightedSamples, sampleWeights, cardCategories, rawDeckCount, effectiveSampleSize, CaptureDeckMetric);
        metrics.AddRange(BuildLiftMetrics(weightedSamples, cardCategories, baseline, rawDeckCount, effectiveSampleSize));
        // Why (WR-03): each of these already fans out per-deck work at MaxConcurrentDeckAnalyses;
        // starting them concurrently doubles peak concurrency to 8 on the 512MB Render tier the
        // cap exists to protect, so they run sequentially instead.
        MeasuredMetric comboDensity = await BuildComboDensityMetricAsync(
            unstrippedWeightedSamples, unstrippedSampleWeights, unstrippedRawDeckCount, unstrippedEffectiveSampleSize,
            CaptureDeckMetric, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<MeasuredMetric> karstenMetrics = await BuildKarstenMetricsAsync(
            unstrippedWeightedSamples, unstrippedSampleWeights, unstrippedRawDeckCount, unstrippedEffectiveSampleSize,
            CaptureDeckMetric, cancellationToken).ConfigureAwait(false);
        metrics.Add(comboDensity);
        metrics.AddRange(karstenMetrics);
        metrics = metrics
            .OrderBy(metric => metric.Metric, StringComparer.Ordinal)
            .ToList();

        CreatorStyleProfile? existingProfile = await _profileStore
            .GetBySlugAsync(creatorSlug, cancellationToken)
            .ConfigureAwait(false);
        IReadOnlyList<StatedRule> statedRules = existingProfile?.StatedRules ?? Array.Empty<StatedRule>();
        IReadOnlyList<FusedTarget> fusedTargets = ProfileFusionEngine.Fuse(
            metrics,
            ToCandidates(statedRules));

        var profile = new CreatorStyleProfile
        {
            Slug = creatorSlug,
            // Why: A mixed-platform builder's profile retains the primary account's platform.
            Platform = platform,
            MinDecks = rawDeckCount,
            InsufficientSample = rawDeckCount < CreatorStyleProfile.MinDeckFloor,
            MeasuredMetrics = metrics,
            StatedRules = statedRules,
            FusedTargets = fusedTargets,
            UpdatedUtc = _nowUtc()
        };

        await _profileStore.UpsertAsync(profile, cancellationToken).ConfigureAwait(false);
        await _curationStore.ReplaceDeckMetricsAsync(creatorSlug, deckMetrics
            .Select(metric => new CreatorDeckMetricValue
            {
                Platform = metric.Platform,
                DeckId = metric.DeckId,
                Metric = metric.Metric,
                Value = metric.Value,
                MeasuredUtc = profile.UpdatedUtc
            })
            .ToArray(), cancellationToken).ConfigureAwait(false);
        return new MeasuredStyleBuildResult
        {
            Profile = profile,
            Samples = countedSamples,
            ExcludedDeckIds = excludedDeckIds,
            CardCategories = cardCategories,
            Baseline = baseline
        };
    }

    private async Task<(IReadOnlyList<CreatorDeckSample> CountedSamples, IReadOnlyList<string> ExcludedDeckIds)> ApplyDeckSelectionAsync(
        string creatorSlug,
        IReadOnlyList<CreatorDeckSample> filteredSamples,
        IReadOnlySet<(string? Platform, string DeckId)> cachedDecks,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<CreatorSkippedDeck> skipped = await _curationStore
            .GetSkippedAsync(creatorSlug, cancellationToken)
            .ConfigureAwait(false);
        HashSet<(string? Platform, string DeckId)> skippedDecks =
            skipped.Select(deck => ((string?)deck.Platform, deck.DeckId)).ToHashSet();

        // Why: An older cached copy of a skipped deck must neither receive a flag nor cause a valid deck to be flagged.
        IReadOnlyList<CreatorDeckSample> flaggedSamples = StapleStripper.FlagNearPrecons(filteredSamples
            .Where(sample => !skippedDecks.Contains((sample.Platform, sample.DeckId)))
            .ToArray());
        var reasons = new List<(string Platform, string DeckId, string Reason)>();
        foreach (CreatorDeckSample sample in flaggedSamples)
        {
            if (sample.Platform is string platform
                && cachedDecks.Contains((platform, sample.DeckId)))
            {
                // Why: An unfinished list takes precedence when both automatic reasons apply.
                string? reason = StapleStripper.IsUndersized(sample.CardCount)
                    ? StapleStripper.UndersizedMarker
                    : sample.ConfidenceMarker == StapleStripper.NearPreconMarker
                        ? StapleStripper.NearPreconMarker
                        : null;
                if (reason is not null)
                {
                    reasons.Add((platform, sample.DeckId, reason));
                }
            }
        }

        // Why: Reasons describe all eligible samples, even when an override changes which decks count.
        await _curationStore.ReplaceAutoExclusionsAsync(creatorSlug, reasons, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<CreatorDeckSelection> selections = await _curationStore
            .GetSelectionsAsync(creatorSlug, cancellationToken)
            .ConfigureAwait(false);
        Dictionary<(string? Platform, string DeckId), CreatorDeckSelection> selectionsByDeck =
            selections.ToDictionary(selection => (selection.Platform, selection.DeckId));

        var countedSamples = new List<CreatorDeckSample>(flaggedSamples.Count);
        var excludedDeckIds = new List<string>();
        int flaggedIndex = 0;
        foreach (CreatorDeckSample filteredSample in filteredSamples)
        {
            bool isSkipped = skippedDecks.Contains((filteredSample.Platform, filteredSample.DeckId));
            // Why: Flagging preserves input order, so skipped decks can retain their original positions for reporting.
            CreatorDeckSample sample = isSkipped ? filteredSample : flaggedSamples[flaggedIndex++];
            (string? Platform, string DeckId) deck = (sample.Platform, sample.DeckId);
            // Why: Skips are platform observations, while a selection belongs to its exact cache row.
            CreatorDeckSelection? selection = cachedDecks.Contains(deck) ? selectionsByDeck.GetValueOrDefault(deck) : null;
            // Why: A cache ID collision can leave an undersized sample without a row to store its reason.
            bool undersizedWithoutSelection = selection is null && StapleStripper.IsUndersized(sample.CardCount);
            if (undersizedWithoutSelection || !CreatorDeckSelection.IsDeckCounted(isSkipped, selection))
            {
                excludedDeckIds.Add(sample.DeckId);
            }
            else
            {
                countedSamples.Add(sample);
            }
        }

        return (countedSamples, excludedDeckIds);
    }

    private static IReadOnlyList<StatedRuleCandidate> ToCandidates(IReadOnlyList<StatedRule> statedRules)
    {
        return statedRules
            .Select(rule => new StatedRuleCandidate
            {
                Category = rule.Category,
                Metric = rule.TargetMetric,
                Value = rule.TargetValue,
                ValueMin = rule.TargetValueMin,
                ValueMax = rule.TargetValueMax,
                Comparator = rule.Comparator,
                Condition = rule.Condition,
                SourceClip = rule.SourceClip,
                Confidence = rule.Confidence,
                VideoDateUtc = rule.VideoDateUtc
            })
            .ToArray();
    }

    private static IReadOnlyDictionary<int, double> BuildFolderWeights(IReadOnlyList<CreatorDeckSample> samples)
    {
        return samples
            .Where(sample => sample.FolderId.HasValue)
            .GroupBy(sample => sample.FolderId!.Value)
            .ToDictionary(group => group.Key, group => group.First().FolderWeight);
    }

    private static List<MeasuredMetric> BuildCategoryMetrics(
        IReadOnlyList<CreatorDeckSample> samples,
        IReadOnlyList<double> weights,
        IReadOnlyDictionary<string, IReadOnlyList<string>> cardCategories,
        int rawDeckCount,
        double effectiveSampleSize,
        Action<IReadOnlyList<CreatorDeckSample>, string, IReadOnlyList<double>> captureDeckMetric)
    {
        var metrics = new List<MeasuredMetric>();
        List<IReadOnlyDictionary<string, int>> perDeckCounts = samples
            .Select(sample => CategoryCounter.CountPerDeck(sample, cardCategories))
            .ToList();
        IEnumerable<string> categories = perDeckCounts
            .SelectMany(counts => counts.Keys)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(category => category, StringComparer.OrdinalIgnoreCase);

        foreach (string category in categories)
        {
            IReadOnlyList<double> perDeckValues = samples
                .Select((sample, index) => sample.CardCount == 0
                    ? 0d
                    : (perDeckCounts[index].TryGetValue(category, out var count) ? (double)count : 0d) / sample.CardCount)
                .ToArray();

            string metricName = $"category_ratio:{category}";
            captureDeckMetric(samples, metricName, perDeckValues);
            metrics.Add(new MeasuredMetric
            {
                Metric = metricName,
                Value = perDeckValues.Count == 0 ? 0 : WeightedAverage(weights, perDeckValues),
                NumDecks = rawDeckCount,
                Distribution = BuildDistribution(perDeckValues, weights, effectiveSampleSize)
            });
        }

        return metrics;
    }

    private static IEnumerable<MeasuredMetric> BuildLiftMetrics(
        IReadOnlyList<CreatorDeckSample> samples,
        IReadOnlyDictionary<string, IReadOnlyList<string>> cardCategories,
        GlobalCategoryBaseline baseline,
        int rawDeckCount,
        double effectiveSampleSize)
    {
        return LiftCalculator.ComputeLift(samples, cardCategories, baseline)
            .Take(MaxLiftMetrics)
            .Select(item => new MeasuredMetric
            {
                Metric = $"lift:{item.CategoryA}|{item.CategoryB}",
                Value = item.Lift,
                NumDecks = rawDeckCount
            })
            .ToList();
    }

    private async Task<MeasuredMetric> BuildComboDensityMetricAsync(
        IReadOnlyList<CreatorDeckSample> samples,
        IReadOnlyList<double> weights,
        int rawDeckCount,
        double effectiveSampleSize,
        Action<IReadOnlyList<CreatorDeckSample>, string, IReadOnlyList<double>> captureDeckMetric,
        CancellationToken cancellationToken)
    {
        var comboCounts = new double[samples.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, samples.Count),
            new ParallelOptions { MaxDegreeOfParallelism = MaxConcurrentDeckAnalyses, CancellationToken = cancellationToken },
            async (index, ct) =>
            {
                comboCounts[index] = await ResolveComboCountAsync(samples[index].Entries, ct).ConfigureAwait(false);
            }).ConfigureAwait(false);

        captureDeckMetric(samples, CreatorDeckMetricKeys.IncludedCombosPerDeck, comboCounts);
        return AverageMetric(CreatorDeckMetricKeys.IncludedCombosPerDeck, weights, comboCounts, rawDeckCount, effectiveSampleSize);
    }

    private async Task<IReadOnlyList<MeasuredMetric>> BuildKarstenMetricsAsync(
        IReadOnlyList<CreatorDeckSample> samples,
        IReadOnlyList<double> weights,
        int rawDeckCount,
        double effectiveSampleSize,
        Action<IReadOnlyList<CreatorDeckSample>, string, IReadOnlyList<double>> captureDeckMetric,
        CancellationToken cancellationToken)
    {
        var reports = new ManabaseReport[samples.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, samples.Count),
            new ParallelOptions { MaxDegreeOfParallelism = MaxConcurrentDeckAnalyses, CancellationToken = cancellationToken },
            async (index, ct) =>
            {
                reports[index] = await AnalyzeDeckAsync(samples[index].Entries, ct).ConfigureAwait(false);
            }).ConfigureAwait(false);

        IReadOnlyList<double> landDelta = reports.Select(report => report.LandDelta).ToArray();
        IReadOnlyList<double> targetLands = reports.Select(report => report.TargetLands).ToArray();
        IReadOnlyList<double> healthScores = reports.Select(report => CreatorStyleDeckAnalysis.ToHealthScore(report.Health)).ToArray();

        const string landDeltaMetric = "karsten:land_delta";
        const string targetLandsMetric = "karsten:target_lands";
        captureDeckMetric(samples, landDeltaMetric, landDelta);
        captureDeckMetric(samples, targetLandsMetric, targetLands);
        captureDeckMetric(samples, CreatorDeckMetricKeys.HealthScore, healthScores);

        return
        [
            AverageMetric(landDeltaMetric, weights, landDelta, rawDeckCount, effectiveSampleSize),
            AverageMetric(targetLandsMetric, weights, targetLands, rawDeckCount, effectiveSampleSize),
            AverageMetric(CreatorDeckMetricKeys.HealthScore, weights, healthScores, rawDeckCount, effectiveSampleSize)
        ];
    }

    private static MeasuredMetric AverageMetric(
        string metricName,
        IReadOnlyList<double> weights,
        IReadOnlyList<double> values,
        int rawDeckCount,
        double effectiveSampleSize)
    {
        return new MeasuredMetric
        {
            Metric = metricName,
            Value = values.Count == 0 ? 0 : WeightedAverage(weights, values),
            NumDecks = rawDeckCount,
            Distribution = BuildDistribution(values, weights, effectiveSampleSize)
        };
    }

    private async Task<double> ResolveComboCountAsync(
        IReadOnlyList<DeckEntry> entries,
        CancellationToken cancellationToken)
    {
        CommanderSpellbookResult? result = await _commanderSpellbookService
            .FindCombosAsync(entries, cancellationToken)
            .ConfigureAwait(false);

        return result?.IncludedCombos.Count ?? 0;
    }

    private async Task<ManabaseReport> AnalyzeDeckAsync(
        IReadOnlyList<DeckEntry> entries,
        CancellationToken cancellationToken)
    {
        // Why (WR-12): delegate to the shared Core helper instead of a private copy so this
        // commander-inference rule cannot drift from SubmittedDeckStatsBuilder's, since the two
        // sides' karsten:*/category_ratio:* metrics are compared head-to-head by the rubric scorer.
        List<DeckEntry> deckCards = CommanderInference.ReflagInferredCommanders(entries.ToList())
            .Where(entry => AnalyzedBoards.Contains(entry.Board ?? string.Empty))
            .ToList();

        if (deckCards.Count == 0)
        {
            return CreatorStyleDeckAnalysis.EmptyReport();
        }

        // Shared with SubmittedDeckStatsBuilder; keep creator-style manabase resolution behavior
        // aligned in CreatorStyleDeckAnalysis.
        return await CreatorStyleDeckAnalysis.AnalyzeDeckAsync(
            deckCards,
            _scryfallCardResolver.ExecuteCollectionAsync,
            _scryfallCardResolver.SearchFallbackCardAsync,
            cardName => _logger.LogDebug("Skipping unresolved creator-style manabase card {CardName}.", cardName),
            "creator-style manabase analysis.",
            cancellationToken).ConfigureAwait(false);
    }

    // Why (CR-03): per-deck folder weights must factor into every averaged metric, not just
    // EffectiveSampleSize, or "measured-weighted" is a false label.
    private static double WeightedAverage(IReadOnlyList<double> weights, IReadOnlyList<double> values)
    {
        double weightSum = weights.Sum();
        if (weightSum <= 0)
        {
            return 0;
        }

        return values.Select((value, index) => value * weights[index]).Sum() / weightSum;
    }

    private static MetricDistribution BuildDistribution(
        IReadOnlyList<double> values,
        IReadOnlyList<double> weights,
        double effectiveSampleSize)
    {
        if (values.Count == 0)
        {
            return new MetricDistribution
            {
                Mean = 0,
                Min = 0,
                Max = 0,
                StdDev = 0,
                EffectiveSampleSize = effectiveSampleSize
            };
        }

        double mean = WeightedAverage(weights, values);
        double weightSum = weights.Sum();
        double variance = weightSum <= 0
            ? 0
            : values.Select((value, index) => weights[index] * Math.Pow(value - mean, 2)).Sum() / weightSum;

        return new MetricDistribution
        {
            Mean = mean,
            Min = values.Min(),
            Max = values.Max(),
            StdDev = Math.Sqrt(variance),
            EffectiveSampleSize = effectiveSampleSize
        };
    }

}
