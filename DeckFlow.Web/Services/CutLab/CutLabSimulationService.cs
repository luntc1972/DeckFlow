using DeckFlow.Core.Manabase;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.FeatureFlags;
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
    private readonly IOracleTagRoleIndexProvider? _oracleTagRoles;
    private readonly IFeatureFlagCache? _featureFlags;
    private readonly Func<IReadOnlyList<DeckCardEntry>, string?, int?, CutLabGoalSettings?, IReadOnlyList<CutLabRoleOverride>?, IOracleTagRoleIndexProvider?, CutLabSimulationResult> _simulationResultBuilder;

    /// <summary>Creates a new <see cref="CutLabSimulationService"/>.</summary>
    /// <param name="resolvedCardCache">Resolved-card cache for working pools.</param>
    /// <param name="deltaCache">Proposal-delta cache for repeated card renders.</param>
    /// <param name="resolver">Shared Scryfall resolver pipeline.</param>
    /// <param name="logger">Structured logger.</param>
    /// <param name="referenceResolver">Shared batch resolver and collection cache.</param>
    /// <param name="oracleTagRoles">Optional oracle tag role index.</param>
    /// <param name="featureFlags">Optional feature flag snapshot cache.</param>
    public CutLabSimulationService(
        CutLabResolvedCardCache resolvedCardCache,
        CutLabDeltaCache deltaCache,
        IScryfallCardResolver resolver,
        ILogger<CutLabSimulationService> logger,
        ScryfallReferenceResolver referenceResolver,
        IOracleTagRoleIndexProvider? oracleTagRoles = null,
        IFeatureFlagCache? featureFlags = null)
    {
        _resolvedCardCache = resolvedCardCache ?? throw new ArgumentNullException(nameof(resolvedCardCache));
        _deltaCache = deltaCache ?? throw new ArgumentNullException(nameof(deltaCache));
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _referenceResolver = referenceResolver ?? throw new ArgumentNullException(nameof(referenceResolver));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _oracleTagRoles = oracleTagRoles;
        _featureFlags = featureFlags;
        _simulationResultBuilder = BuildSnapshotResult;
    }

    internal CutLabSimulationService(
        CutLabResolvedCardCache resolvedCardCache,
        CutLabDeltaCache deltaCache,
        IScryfallCardResolver resolver,
        ILogger<CutLabSimulationService> logger)
        : this(resolvedCardCache, deltaCache, resolver, logger,
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()))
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
        : this(resolvedCardCache, deltaCache, resolver, logger,
            referenceResolver ?? new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()))
    {
        ArgumentNullException.ThrowIfNull(snapshotBuilder);
        _simulationResultBuilder = simulationResultBuilder is null
            ? (entries, experience, trials, goals, overrides, _) => new CutLabSimulationResult
            {
                Snapshot = snapshotBuilder(entries, experience, trials, goals, overrides),
            }
            : (entries, experience, trials, goals, overrides, _) => simulationResultBuilder(entries, experience, trials, goals, overrides);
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

        bool tagRolesEnabled = _featureFlags.IsExplicitlyEnabled(CutLabTagRoleMerger.OracleTagRolesFlagKey);
        string tagContext = TagCacheSuffix(tagRolesEnabled, workingList.Where(card => card.IsCommander).Select(card => card.Name));
        string resolvedPoolKey = poolKey ?? CutLabResolvedCardCache.ComputePoolKey(workingList);
        IReadOnlyList<DeckCardEntry> deckEntries = await ResolveDeckEntries(workingList, resolvedPoolKey, cancellationToken).ConfigureAwait(false);
        return GetOrBuildSnapshot(deckEntries, resolvedPoolKey + tagContext, playExperience, trialsOverride, goals, roleOverrides,
            tagRolesEnabled ? _oracleTagRoles : null);
    }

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

        bool tagRolesEnabled = _featureFlags.IsExplicitlyEnabled(CutLabTagRoleMerger.OracleTagRolesFlagKey);
        string tagContext = TagCacheSuffix(tagRolesEnabled, workingList.Where(card => card.IsCommander).Select(card => card.Name));
        string resolvedPoolKey = poolKey ?? CutLabResolvedCardCache.ComputePoolKey(workingList);
        string resultKey = resolvedPoolKey + tagContext;
        if (_deltaCache.TryGetResult(resultKey, playExperience, trialsOverride, out CutLabSimulationResult? cached, goals, roleOverrides: roleOverrides) && cached is not null)
        {
            return cached;
        }

        IReadOnlyList<DeckCardEntry> deckEntries = await ResolveDeckEntries(workingList, resolvedPoolKey, cancellationToken).ConfigureAwait(false);
        CutLabSimulationResult result = _simulationResultBuilder(deckEntries, playExperience, trialsOverride, goals, roleOverrides,
            tagRolesEnabled ? _oracleTagRoles : null);
        _deltaCache.SetResult(resultKey, playExperience, trialsOverride, result, goals, roleOverrides: roleOverrides);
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
        IReadOnlyList<CutLabRoleOverride>? roleOverrides,
        IOracleTagRoleIndexProvider? oracleTagRoles)
    {
        ManabaseMode mode = CutLabRoleAssigner.ResolveMode(playExperience);
        IReadOnlyList<CardFact> facts = ScryfallCardFactMapper.ToCardFacts(deckEntries);
        ManabaseDeck classifiedDeck = Classify(facts);
        IReadOnlyDictionary<string, IReadOnlyList<string>>? tagRolesByName = oracleTagRoles is null
            ? null
            : BuildTagRolesByName(deckEntries, facts, classifiedDeck.Spells, mode, oracleTagRoles);
        ManabaseDeck deck = TagPlanRoles(classifiedDeck, facts, mode, roleOverrides, tagRolesByName);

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

        bool tagRolesEnabled = _featureFlags.IsExplicitlyEnabled(CutLabTagRoleMerger.OracleTagRolesFlagKey);
        string tagContext = TagCacheSuffix(tagRolesEnabled, currentWorkingList.Where(card => card.IsCommander).Select(card => card.Name));
        string currentPoolKey = poolKey ?? CutLabResolvedCardCache.ComputePoolKey(currentWorkingList);
        string beforeKey = currentPoolKey + tagContext;
        if (_deltaCache.TryGet(beforeKey, candidateCardName, playExperience, out CutLabProposalDeltas? cached, trialsOverride, goals, roleOverrides: roleOverrides) && cached is not null)
        {
            return cached;
        }

        IReadOnlyList<DeckCardEntry> beforeEntries = await ResolveDeckEntries(currentWorkingList, currentPoolKey, cancellationToken).ConfigureAwait(false);
        IOracleTagRoleIndexProvider? oracleTagRoles = tagRolesEnabled ? _oracleTagRoles : null;
        CutLabMetricSnapshot before = GetOrBuildSnapshot(beforeEntries, beforeKey, playExperience, trialsOverride, goals, roleOverrides, oracleTagRoles);
        IReadOnlyList<DeckCardEntry> afterEntries = RemoveCandidate(beforeEntries, candidateCardName);
        string afterPoolKey = CutLabResolvedCardCache.ComputePoolKey(afterEntries.Select(entry => (entry.Card.Name, entry.Quantity)).ToArray());
        string afterTagContext = TagCacheSuffix(tagRolesEnabled, afterEntries.Where(entry => entry.IsCommander).Select(entry => entry.Card.Name));
        CutLabMetricSnapshot after = GetOrBuildSnapshot(afterEntries, afterPoolKey + afterTagContext, playExperience, trialsOverride, goals, roleOverrides, oracleTagRoles);

        CutLabMetricDeltaSet metricDeltaSet = CutLabMetricDeltaSet.From(before.Metrics, after.Metrics);

        CutLabProposalDeltas computed = new()
        {
            CardName = candidateCardName,
            Deltas = metricDeltaSet.Deltas,
            ChangedFamilyCount = metricDeltaSet.ChangedFamilyCount,
        };

        _deltaCache.Set(beforeKey, candidateCardName, playExperience, computed, trialsOverride, goals, roleOverrides: roleOverrides);
        return computed;
    }

    private CutLabMetricSnapshot GetOrBuildSnapshot(
        IReadOnlyList<DeckCardEntry> deckEntries,
        string snapshotKey,
        string? playExperience,
        int? trialsOverride,
        CutLabGoalSettings? goals,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides,
        IOracleTagRoleIndexProvider? oracleTagRoles)
    {
        if (_deltaCache.TryGetSnapshot(snapshotKey, playExperience, trialsOverride, out CutLabMetricSnapshot? cached, goals, roleOverrides: roleOverrides) && cached is not null)
        {
            return cached;
        }

        CutLabSimulationResult result = _simulationResultBuilder(deckEntries, playExperience, trialsOverride, goals, roleOverrides, oracleTagRoles);
        _deltaCache.SetResult(snapshotKey, playExperience, trialsOverride, result, goals, roleOverrides: roleOverrides);
        return result.Snapshot;
    }

    /// <summary>Partitions simulation caches by commander assignment when oracle tag roles are enabled.</summary>
    private static string TagCacheSuffix(bool enabled, IEnumerable<string> commanderNames) => enabled
        ? "|tagRoles:on|cmd:" + string.Join(",", commanderNames.Select(CutLabCardNames.Normalize).Order(StringComparer.Ordinal))
        : string.Empty;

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

    /// <summary>Maps normalized spell names to roles introduced by the index for the resolved deck entries.</summary>
    private static IReadOnlyDictionary<string, IReadOnlyList<string>> BuildTagRolesByName(
        IReadOnlyList<DeckCardEntry> deckEntries,
        IReadOnlyList<CardFact> facts,
        IReadOnlyList<SpellRequirement> spells,
        ManabaseMode mode,
        IOracleTagRoleIndexProvider oracleTagRoles)
    {
        HashSet<string> spellNames = spells.Where(spell => !spell.IsCommander).Select(spell => spell.Name).ToHashSet(StringComparer.Ordinal);
        var tagRolesByName = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        for (int index = 0; index < deckEntries.Count; index++)
        {
            DeckCardEntry entry = deckEntries[index];
            CardFact fact = facts[index];
            if (entry.IsCommander || !spellNames.Contains(fact.Name))
            {
                continue;
            }

            IReadOnlyList<string> indexRoles = CutLabTagRoleMerger.LookupIndexRoles(oracleTagRoles, entry.Card.OracleId);
            if (indexRoles.Count == 0)
            {
                continue;
            }

            IReadOnlyList<string> handRoles = CutLabRoleAssigner.AssignRoles(fact, [], mode);
            IReadOnlyList<string> tagRoles = CutLabTagRoleMerger.Merge(handRoles, indexRoles).TagSourced;
            if (tagRoles.Count > 0)
            {
                tagRolesByName[CutLabCardNames.Normalize(fact.Name)] = tagRoles;
            }
        }

        return tagRolesByName;
    }

    private static ManabaseDeck TagPlanRoles(
        ManabaseDeck deck,
        IReadOnlyList<CardFact> facts,
        ManabaseMode mode,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? tagRolesByName)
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
                    string name = CutLabCardNames.Normalize(spell.Name);
                    if (!factsByName.TryGetValue(name, out CardFact? fact))
                    {
                        return spell;
                    }

                    // Without category or Spellbook sources, use the same heuristic fallback as ManabaseAnalysisService.
                    PlanRole roles = PlanRoleClassifier.Classify(fact, [], false, mode, out bool interactionMeritPreGate);
                    IReadOnlyList<string> tagRoles = spell.IsCommander ? [] : tagRolesByName?.GetValueOrDefault(name) ?? [];
                    bool isNonPermanentFront = CardTypeLine.IsNonPermanentFront(fact.TypeLine);
                    // Tag-derived draw advances the engine plan only on a permanent front.
                    if (!isNonPermanentFront && tagRoles.Contains("draw"))
                    {
                        roles |= PlanRole.Engine;
                    }

                    if (tagRoles.Contains("interaction-mass") || tagRoles.Contains("protection"))
                    {
                        roles |= PlanRole.Interaction;
                        interactionMeritPreGate = true;
                        if (isNonPermanentFront)
                        {
                            roles &= ~(PlanRole.Payoff | PlanRole.Interaction);
                        }
                    }

                    SpellRequirement classifiedSpell = spell with { PlanRoles = roles, IsInteractionSpell = interactionMeritPreGate };
                    CutLabRoleOverride? roleOverride = overridesByName.GetValueOrDefault(name);
                    return roleOverride is null
                        ? classifiedSpell
                        : CutLabRoleOverridePlanRoles.Apply(classifiedSpell, fact, mode, roleOverride, tagRoles);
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
            .Where(fact => !CutLabLockRules.IsLand(fact))
            .GroupBy(fact => CutLabStructuralFindings.ManaValueBucket(fact.ManaValue))
            .Select(bucket => bucket.Sum(fact => fact.Quantity))
            .DefaultIfEmpty(0)
            .Max();
    }
}
