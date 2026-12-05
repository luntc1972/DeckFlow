using DeckFlow.Core.Manabase;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.Manabase;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Builds Cut Lab metric snapshots and proposal deltas by reusing the existing manabase engine.</summary>
public interface ICutLabSimulationService
{
    /// <summary>Builds the metric snapshot plus ancillary per-card and land-summary details for the current working list.</summary>
    /// <param name="workingList">Current working pool cards.</param>
    /// <param name="playExperience">Cut Lab play-experience label used to resolve the shared manabase mode.</param>
    /// <param name="trialsOverride">Optional simulation trial count override; null keeps the engine default.</param>
    /// <param name="poolKey">Optional precomputed pool key for the working list.</param>
    /// <param name="goals">Optional by-turn goal overrides; null keeps the seeded defaults.</param>
    /// <param name="roleOverrides">Optional per-card role overrides for simulation.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<CutLabSimulationResult> BuildSnapshotResult(
        IReadOnlyList<CutLabPoolCard> workingList,
        string? playExperience,
        int? trialsOverride = InLoopTrials,
        string? poolKey = null,
        CutLabGoalSettings? goals = null,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
        CancellationToken cancellationToken = default);

    /// <summary>Gets the current land count and target without computing goal probabilities.</summary>
    async Task<(int Actual, double Target)> GetLandCountsAsync(
        IReadOnlyList<CutLabPoolCard> workingList,
        string? playExperience,
        CancellationToken cancellationToken = default)
    {
        CutLabSimulationResult result = await BuildSnapshotResult(
            workingList, playExperience, cancellationToken: cancellationToken).ConfigureAwait(false);
        return (result.ActualLands, result.TargetLands);
    }

    /// <summary>Builds the metric snapshot for the current working list.</summary>
    /// <param name="workingList">Current working pool cards.</param>
    /// <param name="playExperience">Cut Lab play-experience label used to resolve the shared manabase mode.</param>
    /// <param name="trialsOverride">Optional simulation trial count override; null keeps the engine default.</param>
    /// <param name="poolKey">Optional precomputed pool key for the working list.</param>
    /// <param name="goals">Optional by-turn goal overrides; null keeps the seeded defaults.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The projected seven-family metric snapshot.</returns>
    /// <param name="roleOverrides">Optional per-card role overrides for simulation.</param>
    Task<CutLabMetricSnapshot> BuildSnapshot(
        IReadOnlyList<CutLabPoolCard> workingList,
        string? playExperience,
        int? trialsOverride = InLoopTrials,
        string? poolKey = null,
        CutLabGoalSettings? goals = null,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
        CancellationToken cancellationToken = default);

    /// <summary>Builds proposal deltas for removing a candidate card from the current working list.</summary>
    /// <param name="currentWorkingList">Current working pool cards.</param>
    /// <param name="candidateCardName">Candidate card to remove from the current working list.</param>
    /// <param name="playExperience">Cut Lab play-experience label used to resolve the shared manabase mode.</param>
    /// <param name="trialsOverride">Optional simulation trial count override; null keeps the engine default.</param>
    /// <param name="poolKey">Optional precomputed pool key for the current working list.</param>
    /// <param name="goals">Optional by-turn goal overrides; null keeps the seeded defaults.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The noise-floored proposal deltas keyed to the current working list.</returns>
    /// <param name="roleOverrides">Optional per-card role overrides for simulation.</param>
    Task<CutLabProposalDeltas> ComputeProposalDeltas(
        IReadOnlyList<CutLabPoolCard> currentWorkingList,
        string candidateCardName,
        string? playExperience,
        int? trialsOverride = InLoopTrials,
        string? poolKey = null,
        CutLabGoalSettings? goals = null,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
        CancellationToken cancellationToken = default);

    /// <summary>Default in-loop trial count for Task 103-05 delta snapshots.</summary>
    public const int InLoopTrials = 4000;
}

/// <summary>Per-card popup data projected from the shared manabase castability report.</summary>
public sealed record CutLabSimulationCardView
{
    /// <summary>Rounded mana value shown as CMC in the card popup.</summary>
    public int? Cmc { get; init; }

    /// <summary>Castability percentage for the current working pool.</summary>
    public double? CastPercent { get; init; }
}

/// <summary>Simulation result bundle reused by page render and live UI patching.</summary>
public sealed record CutLabSimulationResult
{
    /// <summary>The seven-family metric snapshot for the simulated pool.</summary>
    public CutLabMetricSnapshot Snapshot { get; init; } = new();

    /// <summary>Per-card popup stats keyed by card name.</summary>
    public IReadOnlyDictionary<string, CutLabSimulationCardView> CastabilityByCardName { get; init; } =
        new Dictionary<string, CutLabSimulationCardView>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Actual lands counted in the current working pool.</summary>
    public int ActualLands { get; init; }

    /// <summary>Manabase target land count for the current working pool.</summary>
    public double TargetLands { get; init; }

    /// <summary>Projects cached simulation popup stats back onto the shared pool-card shape.</summary>
    internal static IReadOnlyList<CutLabPoolCard> ApplySimulationCardData(
        IReadOnlyList<CutLabPoolCard> pool,
        IReadOnlyDictionary<string, CutLabSimulationCardView> castabilityByCardName)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(castabilityByCardName);

        return pool
            .Select(card => castabilityByCardName.TryGetValue(card.Name, out CutLabSimulationCardView? popupData)
                ? card with
                {
                    LastKnownCmc = popupData.Cmc,
                    LastKnownCastPercent = popupData.CastPercent,
                }
                : card)
            .ToArray();
    }
}

/// <summary>Cut Lab simulation service that projects existing engine output into the shared metric contract.</summary>
internal sealed class CutLabSimulationService : ICutLabSimulationService
{
    private readonly CutLabResolvedCardCache _resolvedCardCache;
    private readonly CutLabDeltaCache _deltaCache;
    private readonly IScryfallCardResolver _resolver;
    private readonly ScryfallReferenceResolver _referenceResolver;
    private readonly ILogger<CutLabSimulationService> _logger;
    private readonly Func<IReadOnlyList<DeckCardEntry>, string?, int?, CutLabGoalSettings?, IReadOnlyList<CutLabRoleOverride>?, CutLabMetricSnapshot> _snapshotBuilder;
    private readonly Func<IReadOnlyList<DeckCardEntry>, string?, int?, CutLabGoalSettings?, IReadOnlyList<CutLabRoleOverride>?, CutLabSimulationResult> _simulationResultBuilder;

    /// <summary>Creates a new <see cref="CutLabSimulationService"/>.</summary>
    /// <param name="resolvedCardCache">Resolved-card cache for working pools.</param>
    /// <param name="deltaCache">Proposal-delta cache for repeated card renders.</param>
    /// <param name="resolver">Shared Scryfall resolver pipeline.</param>
    /// <param name="logger">Structured logger.</param>
    /// <param name="referenceResolver">Shared batch resolver and collection cache.</param>
    public CutLabSimulationService(
        CutLabResolvedCardCache resolvedCardCache,
        CutLabDeltaCache deltaCache,
        IScryfallCardResolver resolver,
        ILogger<CutLabSimulationService> logger,
        ScryfallReferenceResolver referenceResolver)
        : this(resolvedCardCache, deltaCache, resolver, logger, BuildSnapshot, BuildSnapshotResult,
            referenceResolver ?? throw new ArgumentNullException(nameof(referenceResolver)))
    {
    }

    internal CutLabSimulationService(
        CutLabResolvedCardCache resolvedCardCache,
        CutLabDeltaCache deltaCache,
        IScryfallCardResolver resolver,
        ILogger<CutLabSimulationService> logger)
        : this(resolvedCardCache, deltaCache, resolver, logger, BuildSnapshot, BuildSnapshotResult)
    {
    }

    internal CutLabSimulationService(
        CutLabResolvedCardCache resolvedCardCache,
        CutLabDeltaCache deltaCache,
        IScryfallCardResolver resolver,
        ILogger<CutLabSimulationService> logger,
        Func<IReadOnlyList<DeckCardEntry>, string?, int?, CutLabGoalSettings?, IReadOnlyList<CutLabRoleOverride>?, CutLabMetricSnapshot> snapshotBuilder,
        Func<IReadOnlyList<DeckCardEntry>, string?, int?, CutLabGoalSettings?, IReadOnlyList<CutLabRoleOverride>?, CutLabSimulationResult>? simulationResultBuilder = null,
        ScryfallReferenceResolver? referenceResolver = null)
    {
        _resolvedCardCache = resolvedCardCache ?? throw new ArgumentNullException(nameof(resolvedCardCache));
        _deltaCache = deltaCache ?? throw new ArgumentNullException(nameof(deltaCache));
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _referenceResolver = referenceResolver ?? new ScryfallReferenceResolver(_resolver, new ScryfallCollectionCardCache());
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _snapshotBuilder = snapshotBuilder ?? throw new ArgumentNullException(nameof(snapshotBuilder));
        _simulationResultBuilder = simulationResultBuilder
            ?? ((entries, experience, trials, goals, overrides) => new CutLabSimulationResult
            {
                Snapshot = _snapshotBuilder(entries, experience, trials, goals, overrides),
            });
    }

    /// <inheritdoc />
    public async Task<CutLabMetricSnapshot> BuildSnapshot(
        IReadOnlyList<CutLabPoolCard> workingList,
        string? playExperience,
        int? trialsOverride = ICutLabSimulationService.InLoopTrials,
        string? poolKey = null,
        CutLabGoalSettings? goals = null,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workingList);

        return await GetOrBuildSnapshot(workingList, playExperience, trialsOverride, goals, roleOverrides, cancellationToken, poolKey).ConfigureAwait(false);
    }

    private static CutLabMetricSnapshot BuildSnapshot(
        IReadOnlyList<DeckCardEntry> deckEntries,
        string? playExperience,
        int? trialsOverride,
        CutLabGoalSettings? goals,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides)
        => BuildSnapshotResult(deckEntries, playExperience, trialsOverride, goals, roleOverrides).Snapshot;

    /// <inheritdoc />
    public async Task<CutLabSimulationResult> BuildSnapshotResult(
        IReadOnlyList<CutLabPoolCard> workingList,
        string? playExperience,
        int? trialsOverride = ICutLabSimulationService.InLoopTrials,
        string? poolKey = null,
        CutLabGoalSettings? goals = null,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workingList);

        string resolvedPoolKey = poolKey ?? CutLabResolvedCardCache.ComputePoolKey(workingList);
        if (_deltaCache.TryGetResult(resolvedPoolKey, playExperience, trialsOverride, out CutLabSimulationResult? cached, goals, roleOverrides: roleOverrides) && cached is not null)
        {
            return cached;
        }

        IReadOnlyList<DeckCardEntry> deckEntries = await ResolveDeckEntries(workingList, resolvedPoolKey, cancellationToken).ConfigureAwait(false);
        CutLabSimulationResult result = _simulationResultBuilder(deckEntries, playExperience, trialsOverride, goals, roleOverrides);
        _deltaCache.SetResult(resolvedPoolKey, playExperience, trialsOverride, result, goals, roleOverrides: roleOverrides);
        return result;
    }

    /// <inheritdoc />
    public async Task<(int Actual, double Target)> GetLandCountsAsync(
        IReadOnlyList<CutLabPoolCard> workingList,
        string? playExperience,
        CancellationToken cancellationToken = default)
    {
        string[] names = workingList.Select(card => card.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var cardsByName = new Dictionary<string, ScryfallCardData>(StringComparer.OrdinalIgnoreCase);
        var missingNames = new List<string>();
        foreach (string name in names)
        {
            if (_resolvedCardCache.FindCard(name) is { } card)
            {
                cardsByName.Add(name, card);
            }
            else if (_resolvedCardCache.IsKnownMissing(name))
            {
                throw new InvalidOperationException($"Cut Lab simulation could not resolve '{name}'.");
            }
            else
            {
                missingNames.Add(name);
            }
        }

        IReadOnlyList<ScryfallCardData> resolved = await ResolveCardDataAsync(missingNames, cancellationToken).ConfigureAwait(false);
        for (int index = 0; index < missingNames.Count; index++)
        {
            cardsByName.Add(missingNames[index], resolved[index]);
        }

        IReadOnlyList<DeckCardEntry> entries = BuildDeckEntries(workingList, workingList.Select(card => cardsByName[card.Name]));
        ManabaseDeck deck = Classify(ScryfallCardFactMapper.ToCardFacts(entries));
        int commanderCount = Math.Max(1, deck.CommanderCount);
        ManabaseMode mode = CutLabRoleAssigner.ResolveMode(playExperience);
        double target = mode == ManabaseMode.Cedh
            ? KarstenManabase.CedhLandTarget(
                deck.TotalCards, commanderCount, deck.AverageManaValue, deck.RampAndDrawUnderThree, deck.FastMana,
                GetLandContext(mode), deck.OneShots.Count, ritualLandCredit: true)
            : KarstenManabase.SingletonLandTarget(
                deck.TotalCards, commanderCount, deck.AverageManaValue, deck.RampAndDrawUnderThree, deck.FastMana);
        return (deck.Sources.Count(source => source.IsLand), target);
    }

    private static ManabaseDeck Classify(IReadOnlyList<CardFact> facts)
        => ManabaseClassifier.Classify(
            facts,
            isSingleton: true,
            rampCreditV2: true,
            landRampSim: true,
            payLifeUntapped: true,
            checkLandUntapped: true,
            restrictedLands: true);

    private static CedhLandContext GetLandContext(ManabaseMode mode)
        => mode == ManabaseMode.Cedh ? new CedhLandContext(null, 0, Enabled: true) : CedhLandContext.Disabled;

    private static CutLabSimulationResult BuildSnapshotResult(
        IReadOnlyList<DeckCardEntry> deckEntries,
        string? playExperience,
        int? trialsOverride,
        CutLabGoalSettings? goals,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides)
    {
        ManabaseMode mode = CutLabRoleAssigner.ResolveMode(playExperience);
        IReadOnlyList<CardFact> facts = ScryfallCardFactMapper.ToCardFacts(deckEntries);
        ManabaseDeck deck = TagPlanRoles(Classify(facts), facts, mode, roleOverrides);

        // Why: 103-01 measured 5,164 ms at DefaultTrials on a 147-card pool. In-loop Cut Lab deltas
        // therefore default to 4,000 trials here, while callers can pass null for full-fidelity runs.
        ManabaseReport report = ManabaseAnalyzer.Analyze(
            deck,
            mode,
            useManaQuantity: true,
            colorAwareMulligan: true,
            gateRampOnCastable: true,
            ritualBurst: true,
            ritualLandCredit: true,
            scryCredit: true,
            colorlessSnow: true,
            keepShapes: true,
            interactionLens: mode == ManabaseMode.Cedh,
            useHealthBandCastability: true,
            useHealthBandHeadlineFloor: true,
            cedhContext: GetLandContext(mode),
            trialsOverride: trialsOverride);

        IReadOnlyList<CutLabMetricValue> metrics = BuildMetrics(report, deck, facts, goals);
        return new CutLabSimulationResult
        {
            Snapshot = new CutLabMetricSnapshot { Metrics = metrics },
            CastabilityByCardName = report.Castability.ToDictionary(
                row => row.Name,
                row => new CutLabSimulationCardView
                {
                    Cmc = row.ManaValue,
                    CastPercent = row.CastPercent,
                },
                StringComparer.OrdinalIgnoreCase),
            ActualLands = report.ActualLands,
            TargetLands = report.TargetLands,
        };
    }

    /// <inheritdoc />
    public async Task<CutLabProposalDeltas> ComputeProposalDeltas(
        IReadOnlyList<CutLabPoolCard> currentWorkingList,
        string candidateCardName,
        string? playExperience,
        int? trialsOverride = ICutLabSimulationService.InLoopTrials,
        string? poolKey = null,
        CutLabGoalSettings? goals = null,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currentWorkingList);
        ArgumentException.ThrowIfNullOrWhiteSpace(candidateCardName);

        string currentPoolKey = poolKey ?? CutLabResolvedCardCache.ComputePoolKey(currentWorkingList);
        if (_deltaCache.TryGet(currentPoolKey, candidateCardName, playExperience, out CutLabProposalDeltas? cached, trialsOverride, goals, roleOverrides: roleOverrides) && cached is not null)
        {
            return cached;
        }

        IReadOnlyList<DeckCardEntry> beforeEntries = await ResolveDeckEntries(currentWorkingList, currentPoolKey, cancellationToken).ConfigureAwait(false);
        CutLabMetricSnapshot before = GetOrBuildSnapshot(beforeEntries, currentPoolKey, playExperience, trialsOverride, goals, roleOverrides);
        IReadOnlyList<DeckCardEntry> afterEntries = RemoveCandidate(beforeEntries, candidateCardName);
        string afterPoolKey = CutLabResolvedCardCache.ComputePoolKey(afterEntries.Select(entry => (entry.Card.Name, entry.Quantity)).ToArray());
        CutLabMetricSnapshot after = GetOrBuildSnapshot(afterEntries, afterPoolKey, playExperience, trialsOverride, goals, roleOverrides);

        CutLabMetricDeltaSet metricDeltaSet = CutLabMetricDeltaSet.From(before.Metrics, after.Metrics);

        CutLabProposalDeltas computed = new()
        {
            CardName = candidateCardName,
            Deltas = metricDeltaSet.Deltas,
            ChangedFamilyCount = metricDeltaSet.ChangedFamilyCount,
        };

        _deltaCache.Set(currentPoolKey, candidateCardName, playExperience, computed, trialsOverride, goals, roleOverrides: roleOverrides);
        return computed;
    }

    private CutLabMetricSnapshot GetOrBuildSnapshot(
        IReadOnlyList<DeckCardEntry> deckEntries,
        string poolKey,
        string? playExperience,
        int? trialsOverride,
        CutLabGoalSettings? goals,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides)
    {
        if (_deltaCache.TryGetSnapshot(poolKey, playExperience, trialsOverride, out CutLabMetricSnapshot? cached, goals, roleOverrides: roleOverrides) && cached is not null)
        {
            return cached;
        }

        CutLabSimulationResult result = _simulationResultBuilder(deckEntries, playExperience, trialsOverride, goals, roleOverrides);
        _deltaCache.SetResult(poolKey, playExperience, trialsOverride, result, goals, roleOverrides: roleOverrides);
        return result.Snapshot;
    }

    private async Task<CutLabMetricSnapshot> GetOrBuildSnapshot(
        IReadOnlyList<CutLabPoolCard> workingList,
        string? playExperience,
        int? trialsOverride,
        CutLabGoalSettings? goals,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides,
        CancellationToken cancellationToken,
        string? poolKeyOverride = null)
    {
        string poolKey = poolKeyOverride ?? CutLabResolvedCardCache.ComputePoolKey(workingList);
        IReadOnlyList<DeckCardEntry> deckEntries = await ResolveDeckEntries(workingList, poolKey, cancellationToken).ConfigureAwait(false);
        return GetOrBuildSnapshot(deckEntries, poolKey, playExperience, trialsOverride, goals, roleOverrides);
    }

    private async Task<IReadOnlyList<DeckCardEntry>> ResolveDeckEntries(
        IReadOnlyList<CutLabPoolCard> workingList,
        string poolKey,
        CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, ScryfallCardData>? cardsByName;
        IReadOnlyList<ScryfallCardData> cards;
        if (!_resolvedCardCache.TryGetLookup(poolKey, out cardsByName) || cardsByName is null)
        {
            string[] names = workingList.Select(card => card.Name).ToArray();
            cards = await ResolveCardDataAsync(names, cancellationToken).ConfigureAwait(false);
            _resolvedCardCache.Set(poolKey, cards);
            _logger.LogInformation("Resolved {CardCount} Cut Lab cards for snapshot pool {PoolKey}.", cards.Count, poolKey);
        }
        else
        {
            cards = workingList
                .Select(poolCard =>
                {
                    string normalizedName = CutLabCardNames.Normalize(poolCard.Name);
                    return cardsByName.TryGetValue(normalizedName, out ScryfallCardData? card)
                    ? card
                    : throw new InvalidOperationException($"Cut Lab resolved-card cache was missing '{poolCard.Name}' for pool {poolKey}.");
                })
                .ToArray();
        }

        return BuildDeckEntries(workingList, cards);
    }

    private async Task<IReadOnlyList<ScryfallCardData>> ResolveCardDataAsync(
        IReadOnlyList<string> names,
        CancellationToken cancellationToken)
    {
        if (names.Count == 0)
        {
            return [];
        }

        IReadOnlyDictionary<string, ScryfallCard> resolved;
        try
        {
            ScryfallBatchResolution batch = await _referenceResolver.ResolveBatchAsync(
                names.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                _resolver.ResolveSingleAsync,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            resolved = batch.Resolutions.ToDictionary(
                resolution => resolution.RequestName,
                resolution => resolution.Card,
                StringComparer.OrdinalIgnoreCase);
        }
        catch (ScryfallReferenceCollectionException)
        {
            // Preserve the original per-card fallback in working-list order.
            var fallbackCards = new List<ScryfallCardData>(names.Count);
            foreach (string name in names)
            {
                ScryfallCard? card = await _resolver.ResolveSingleAsync(name, cancellationToken).ConfigureAwait(false);
                fallbackCards.Add(RememberResolvedCard(name, card));
            }

            return fallbackCards;
        }

        return names.Select(name => RememberResolvedCard(name, resolved.GetValueOrDefault(name))).ToArray();
    }

    private ScryfallCardData RememberResolvedCard(string name, ScryfallCard? card)
    {
        if (card is null)
        {
            _resolvedCardCache.RememberMissingCard(name);
            throw new InvalidOperationException($"Cut Lab simulation could not resolve '{name}'.");
        }

        ScryfallCardData cardData = ScryfallCardDataMapper.ToCardData(card);
        _resolvedCardCache.RememberCard(name, cardData);
        return cardData;
    }

    private static IReadOnlyList<DeckCardEntry> BuildDeckEntries(
        IReadOnlyList<CutLabPoolCard> workingList,
        IEnumerable<ScryfallCardData> cards)
    {
        return workingList
            .Zip(
                cards,
                (poolCard, card) => new DeckCardEntry
                {
                    Card = card,
                    Quantity = poolCard.Quantity,
                    IsCommander = poolCard.IsCommander,
                })
            .ToArray();
    }

    private static IReadOnlyList<CutLabMetricValue> BuildMetrics(
        ManabaseReport report,
        ManabaseDeck deck,
        IReadOnlyList<CardFact> facts,
        CutLabGoalSettings? goals)
    {
        goals ??= new CutLabGoalSettings();
        CardCastability? commander = report.Castability.FirstOrDefault(row => row.IsCommander);
        CardCastability[] engineRows = PlanRows(deck, report, PlanRole.Engine);
        CardCastability[] lineRows = PlanRows(deck, report, PlanRole.Engine | PlanRole.Payoff | PlanRole.TutorCombo | PlanRole.Interaction);
        CutLabMetricValue[] metrics =
        [
            Metric(CutLabMetricKind.CommanderOnTime, CutLabMetricFamily.CommanderOnTime, "Commander on time", commander?.CastPercent ?? 0, CutLabMetricUnit.Percent),
            Metric(CutLabMetricKind.KeepableHand, CutLabMetricFamily.KeepableHand, "Keepable hand", report.MulliganEvaluation?.KeepableHandPercent ?? 0, CutLabMetricUnit.Percent),
            Metric(CutLabMetricKind.ManaColorReliability, CutLabMetricFamily.ManaColorReliability, "Mana and color reliability", report.ColorFindings.FirstOrDefault()?.AverageCastPercent ?? 0, CutLabMetricUnit.Percent),
            Metric(CutLabMetricKind.EarlyInteraction, CutLabMetricFamily.EarlyInteraction, "Early interaction", EarlyInteractionValue(report.InteractionLens), CutLabMetricUnit.Percent),
            Metric(CutLabMetricKind.PlanPresence, CutLabMetricFamily.PlanPresence, "Plan presence", report.MulliganEvaluation?.PlanPresence?.PlanPresencePercent ?? 0, CutLabMetricUnit.Percent),
            Metric(CutLabMetricKind.CommanderByTurn, CutLabMetricFamily.CategoryByTurn, CutLabGoalRules.FormatGoalLabel(CutLabMetricKind.CommanderByTurn, goals.CommanderByTurn), PercentByTurn(commander, goals.CommanderByTurn), CutLabMetricUnit.Percent),
            Metric(CutLabMetricKind.EngineByTurn, CutLabMetricFamily.CategoryByTurn, CutLabGoalRules.FormatGoalLabel(CutLabMetricKind.EngineByTurn, goals.EngineByTurn), MaxPercentByTurn(engineRows, goals.EngineByTurn), CutLabMetricUnit.Percent),
            Metric(CutLabMetricKind.RepresentativeLineByTurn, CutLabMetricFamily.CategoryByTurn, CutLabGoalRules.FormatGoalLabel(CutLabMetricKind.RepresentativeLineByTurn, goals.RepresentativeLineByTurn), MaxPercentByTurn(lineRows, goals.RepresentativeLineByTurn), CutLabMetricUnit.Percent),
            Metric(CutLabMetricKind.Flood, CutLabMetricFamily.FloodScrewCurveRisk, "Flood", Math.Max(0, report.LandDelta), CutLabMetricUnit.Cards),
            Metric(CutLabMetricKind.Screw, CutLabMetricFamily.FloodScrewCurveRisk, "Screw", report.MulliganEvaluation?.MulliganTo5Percent ?? 0, CutLabMetricUnit.Percent),
            Metric(CutLabMetricKind.Curve, CutLabMetricFamily.FloodScrewCurveRisk, "Curve", CurveCongestionValue(facts), CutLabMetricUnit.Cards),
        ];

        return metrics.Where(metric => double.IsFinite(metric.Value)).ToArray();
    }

    private static CutLabMetricValue Metric(
        CutLabMetricKind kind,
        CutLabMetricFamily family,
        string label,
        double value,
        CutLabMetricUnit unit)
        => new()
        {
            Kind = kind,
            Family = family,
            Label = label,
            Value = value,
            Unit = unit,
        };

    private static IReadOnlyList<DeckCardEntry> RemoveCandidate(
        IReadOnlyList<DeckCardEntry> currentEntries,
        string candidateCardName)
    {
        string normalizedCandidateName = CutLabCardNames.Normalize(candidateCardName);
        List<DeckCardEntry> remainingEntries = new(currentEntries.Count);
        foreach (DeckCardEntry entry in currentEntries)
        {
            if (string.Equals(CutLabCardNames.Normalize(entry.Card.Name), normalizedCandidateName, StringComparison.Ordinal))
            {
                remainingEntries.AddRange(currentEntries.Skip(remainingEntries.Count + 1));
                return remainingEntries;
            }

            remainingEntries.Add(entry);
        }

        return remainingEntries;
    }

    private static ManabaseDeck TagPlanRoles(
        ManabaseDeck deck,
        IReadOnlyList<CardFact> facts,
        ManabaseMode mode,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides)
    {
        IReadOnlyDictionary<string, CardFact> factsByName = CutLabCardNames.ToLastWinsDictionary(
            facts,
            fact => fact.Name);
        var overridesByName = CutLabRoleOverrideRules.BuildLookup(roleOverrides);
        return deck with
        {
            Spells = deck.Spells
                .Select(spell =>
                {
                    if (!factsByName.TryGetValue(CutLabCardNames.Normalize(spell.Name), out CardFact? fact))
                    {
                        return spell;
                    }

                    // Why: this service is intentionally scoped to resolver/cache/logger dependencies.
                    // With no category or Spellbook sources available, mirror ManabaseAnalysisService's
                    // heuristic fallback tier and leave the richer upstream sources fail-open.
                    PlanRole roles = PlanRoleClassifier.Classify(fact, [], false, mode, out bool interactionMeritPreGate);
                    SpellRequirement classifiedSpell = spell with { PlanRoles = roles, IsInteractionSpell = interactionMeritPreGate };
                    CutLabRoleOverride? roleOverride = overridesByName.GetValueOrDefault(CutLabCardNames.Normalize(fact.Name));
                    return roleOverride is null
                        ? classifiedSpell
                        : CutLabRoleOverridePlanRoles.Apply(classifiedSpell, fact, mode, roleOverride);
                })
                .ToArray(),
        };
    }

    private static CardCastability[] PlanRows(ManabaseDeck deck, ManabaseReport report, PlanRole roles)
    {
        var rowsByName = report.Castability.ToDictionary(row => row.Name, StringComparer.OrdinalIgnoreCase);
        return deck.Spells
            .Where(spell => (spell.PlanRoles & roles) != 0)
            .Select(spell => rowsByName.TryGetValue(spell.Name, out CardCastability? row) ? row : null)
            .Where(row => row is not null)
            .Cast<CardCastability>()
            .ToArray();
    }

    private static double EarlyInteractionValue(ManabaseInteractionLens? lens)
    {
        if (lens is null)
        {
            return double.NegativeInfinity;
        }

        return lens.QualifyingCount == 0
            ? 0
            : Math.Round((100.0 * lens.OnTargetCount) / lens.QualifyingCount, 1);
    }

    private static double MaxPercentByTurn(IReadOnlyList<CardCastability> rows, int turn)
        => rows.Count == 0 ? 0 : rows.Max(row => PercentByTurn(row, turn));

    private static double PercentByTurn(CardCastability? row, int turn)
    {
        if (row is null)
        {
            return 0;
        }

        if (row.EarlyCastPercents.Count == 0)
        {
            return turn >= row.OnCurveTurn ? row.CastPercent : 0;
        }

        if (turn >= row.OnCurveTurn)
        {
            return row.CastPercent;
        }

        int index = Math.Clamp(turn - 1, 0, row.EarlyCastPercents.Count - 1);
        return row.EarlyCastPercents[index];
    }

    /// <summary>Returns the quantity-weighted size of the largest nonland mana-value bucket.</summary>
    private static double CurveCongestionValue(IReadOnlyList<CardFact> facts)
    {
        // Why: Curve is a continuous quantity metric; thresholded findings would make one cut
        // crossing the congestion boundary change the value by the whole bucket.
        return facts
            .Where(fact => !CutLabLockRules.IsLand(fact.TypeLine))
            .GroupBy(fact => CutLabStructuralFindings.ManaValueBucket(fact.ManaValue))
            .Select(bucket => bucket.Sum(fact => fact.Quantity))
            .DefaultIfEmpty(0)
            .Max();
    }
}
