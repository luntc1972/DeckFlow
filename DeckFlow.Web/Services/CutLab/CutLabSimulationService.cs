using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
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
    /// <param name="simRoles">Optional displayed roles to use for simulation plan flags.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<CutLabSimulationResult> BuildSnapshotResult(
        IReadOnlyList<CutLabPoolCard> workingList,
        string? playExperience,
        int? trialsOverride = InLoopTrials,
        string? poolKey = null,
        CutLabGoalSettings? goals = null,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
        CutLabSimRoles? simRoles = null,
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
    /// <param name="simRoles">Optional displayed roles to use for simulation plan flags.</param>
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
        CutLabSimRoles? simRoles = null,
        CancellationToken cancellationToken = default);

    /// <summary>Builds proposal deltas for removing a candidate card from the current working list.</summary>
    /// <param name="currentWorkingList">Current working pool cards.</param>
    /// <param name="candidateCardName">Candidate card to remove from the current working list.</param>
    /// <param name="playExperience">Cut Lab play-experience label used to resolve the shared manabase mode.</param>
    /// <param name="trialsOverride">Optional simulation trial count override; null keeps the engine default.</param>
    /// <param name="poolKey">Optional precomputed pool key for the current working list.</param>
    /// <param name="goals">Optional by-turn goal overrides; null keeps the seeded defaults.</param>
    /// <param name="simRoles">Optional displayed roles to use for simulation plan flags.</param>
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
        CutLabSimRoles? simRoles = null,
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
    private readonly Func<IReadOnlyList<DeckCardEntry>, string?, int?, CutLabGoalSettings?, IReadOnlyList<CutLabRoleOverride>?, IOracleTagRoleIndexProvider?,
        CutLabSimRoles?, HashSet<string>?, Action<IReadOnlyList<SpellRequirement>>?, CutLabSimulationResult> _simulationResultBuilder;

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
            ? (entries, experience, trials, goals, overrides, _, _, _, _) => new CutLabSimulationResult
            {
                Snapshot = snapshotBuilder(entries, experience, trials, goals, overrides),
            }
            : (entries, experience, trials, goals, overrides, _, _, _, _) => simulationResultBuilder(entries, experience, trials, goals, overrides);
    }

    /// <inheritdoc />
    public async Task<CutLabMetricSnapshot> BuildSnapshot(
        IReadOnlyList<CutLabPoolCard> workingList,
        string? playExperience,
        int? trialsOverride = ICutLabSimulationService.InLoopTrials,
        string? poolKey = null,
        CutLabGoalSettings? goals = null,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
        CutLabSimRoles? simRoles = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workingList);

        bool tagRolesEnabled = _featureFlags.IsExplicitlyEnabled(CutLabTagRoleMerger.OracleTagRolesFlagKey);
        string resolvedPoolKey = poolKey ?? CutLabResolvedCardCache.ComputePoolKey(workingList);
        var list = new SimulationList(resolvedPoolKey, CommanderNames(workingList), tagRolesEnabled, simRoles);
        IReadOnlyList<DeckCardEntry> deckEntries = await ResolveDeckEntries(workingList, resolvedPoolKey, cancellationToken).ConfigureAwait(false);
        HashSet<string>? missingRoles = simRoles is null ? null : new(CutLabCardNames.Comparer);
        CutLabMetricSnapshot snapshot = GetOrBuildSnapshot(deckEntries, list, playExperience, trialsOverride, goals, roleOverrides,
            tagRolesEnabled ? _oracleTagRoles : null, simRoles, missingRoles, nameof(BuildSnapshot), "single");
        WarnMissingRoles(missingRoles);
        return snapshot;
    }

    /// <inheritdoc />
    public async Task<CutLabSimulationResult> BuildSnapshotResult(
        IReadOnlyList<CutLabPoolCard> workingList,
        string? playExperience,
        int? trialsOverride = ICutLabSimulationService.InLoopTrials,
        string? poolKey = null,
        CutLabGoalSettings? goals = null,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
        CutLabSimRoles? simRoles = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workingList);

        bool tagRolesEnabled = _featureFlags.IsExplicitlyEnabled(CutLabTagRoleMerger.OracleTagRolesFlagKey);
        string resolvedPoolKey = poolKey ?? CutLabResolvedCardCache.ComputePoolKey(workingList);
        var list = new SimulationList(resolvedPoolKey, CommanderNames(workingList), tagRolesEnabled, simRoles);
        bool bypass = simRoles?.Degraded == true;
        if (!bypass && _deltaCache.TryGetResult(list.Key, playExperience, trialsOverride, out CutLabSimulationResult? cached, goals, roleOverrides: roleOverrides) && cached is not null)
        {
            TracePlanRoles(nameof(BuildSnapshotResult), "single", list, simRoles, "hit", roleOverrides);
            return cached;
        }

        IReadOnlyList<DeckCardEntry> deckEntries = await ResolveDeckEntries(workingList, resolvedPoolKey, cancellationToken).ConfigureAwait(false);
        HashSet<string>? missingRoles = simRoles is null ? null : new(CutLabCardNames.Comparer);
        CutLabSimulationResult result = BuildAndCacheResult(deckEntries, list, playExperience, trialsOverride, goals, roleOverrides,
            tagRolesEnabled ? _oracleTagRoles : null, simRoles, missingRoles, nameof(BuildSnapshotResult), "single");
        WarnMissingRoles(missingRoles);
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
        bool cedhIntent = HasCedhIntent(playExperience, mode);
        double target = cedhIntent
            ? KarstenManabase.CedhLandTarget(
                deck.TotalCards, commanderCount, deck.AverageManaValue, deck.RampAndDrawUnderThree, deck.FastMana,
                GetLandContext(cedhIntent), deck.OneShots.Count, ritualLandCredit: true)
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

    private static bool HasCedhIntent(string? playExperience, ManabaseMode mode)
        => CutLabFloorDefaults.ResolveBracket(null, playExperience ?? string.Empty).CedhIntent || mode == ManabaseMode.Cedh;

    private static CedhLandContext GetLandContext(bool cedhIntent)
        => cedhIntent ? new CedhLandContext(null, 0, Enabled: true) : CedhLandContext.Disabled;

    private static CutLabSimulationResult BuildSnapshotResult(
        IReadOnlyList<DeckCardEntry> deckEntries,
        string? playExperience,
        int? trialsOverride,
        CutLabGoalSettings? goals,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides,
        IOracleTagRoleIndexProvider? oracleTagRoles,
        CutLabSimRoles? simRoles,
        HashSet<string>? missingRoles,
        Action<IReadOnlyList<SpellRequirement>>? trace)
    {
        ManabaseMode mode = CutLabRoleAssigner.ResolveMode(playExperience);
        IReadOnlyList<CardFact> facts = ScryfallCardFactMapper.ToCardFacts(deckEntries);
        ManabaseDeck classifiedDeck = Classify(facts);
        IReadOnlyDictionary<string, IReadOnlyList<string>>? tagRolesByName = simRoles is null && oracleTagRoles is not null
            ? BuildTagRolesByName(deckEntries, facts, classifiedDeck.Spells, mode, oracleTagRoles)
            : null;
        ManabaseDeck deck = TagPlanRoles(classifiedDeck, facts, mode, roleOverrides, tagRolesByName, simRoles, missingRoles);
        trace?.Invoke(deck.Spells);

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
            cedhContext: GetLandContext(HasCedhIntent(playExperience, mode)),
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
        CutLabSimRoles? simRoles = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currentWorkingList);
        ArgumentException.ThrowIfNullOrWhiteSpace(candidateCardName);

        bool tagRolesEnabled = _featureFlags.IsExplicitlyEnabled(CutLabTagRoleMerger.OracleTagRolesFlagKey);
        string currentPoolKey = poolKey ?? CutLabResolvedCardCache.ComputePoolKey(currentWorkingList);
        var beforeList = new SimulationList(currentPoolKey, CommanderNames(currentWorkingList), tagRolesEnabled, simRoles);
        bool bypass = simRoles?.Degraded == true;
        if (!bypass && _deltaCache.TryGet(beforeList.Key, candidateCardName, playExperience, out CutLabProposalDeltas? cached, trialsOverride, goals, roleOverrides: roleOverrides) && cached is not null)
        {
            if (_logger.IsEnabled(LogLevel.Debug))
            {
                SimulationList cachedAfterList = GetCachedDeltaAfterList(currentWorkingList, candidateCardName, currentPoolKey, tagRolesEnabled, simRoles);
                TracePlanRoles(nameof(ComputeProposalDeltas), "before", beforeList, simRoles, "delta", roleOverrides);
                TracePlanRoles(nameof(ComputeProposalDeltas), "after", cachedAfterList, simRoles, "delta", roleOverrides);
            }
            return cached;
        }

        IReadOnlyList<DeckCardEntry> beforeEntries = await ResolveDeckEntries(currentWorkingList, currentPoolKey, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<DeckCardEntry> afterEntries = RemoveCandidate(beforeEntries, candidateCardName);
        SimulationList afterList = CreateAfterList(afterEntries, tagRolesEnabled, simRoles);
        IOracleTagRoleIndexProvider? oracleTagRoles = tagRolesEnabled ? _oracleTagRoles : null;
        HashSet<string>? missingRoles = simRoles is null ? null : new(CutLabCardNames.Comparer);
        CutLabMetricSnapshot before = GetOrBuildSnapshot(beforeEntries, beforeList, playExperience, trialsOverride, goals, roleOverrides,
            oracleTagRoles, simRoles, missingRoles, nameof(ComputeProposalDeltas), "before");
        CutLabMetricSnapshot after = GetOrBuildSnapshot(afterEntries, afterList, playExperience, trialsOverride, goals, roleOverrides,
            oracleTagRoles, simRoles, missingRoles, nameof(ComputeProposalDeltas), "after");
        WarnMissingRoles(missingRoles);

        CutLabMetricDeltaSet metricDeltaSet = CutLabMetricDeltaSet.From(before.Metrics, after.Metrics);

        CutLabProposalDeltas computed = new()
        {
            CardName = candidateCardName,
            Deltas = metricDeltaSet.Deltas,
            ChangedFamilyCount = metricDeltaSet.ChangedFamilyCount,
        };

        if (!bypass)
        {
            _deltaCache.Set(beforeList.Key, candidateCardName, playExperience, computed, trialsOverride, goals, roleOverrides: roleOverrides);
        }
        return computed;
    }

    private CutLabMetricSnapshot GetOrBuildSnapshot(
        IReadOnlyList<DeckCardEntry> deckEntries,
        SimulationList list,
        string? playExperience,
        int? trialsOverride,
        CutLabGoalSettings? goals,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides,
        IOracleTagRoleIndexProvider? oracleTagRoles,
        CutLabSimRoles? simRoles,
        HashSet<string>? missingRoles,
        string operation,
        string listRole)
    {
        if (simRoles?.Degraded != true && _deltaCache.TryGetSnapshot(list.Key, playExperience, trialsOverride, out CutLabMetricSnapshot? cached, goals, roleOverrides: roleOverrides) && cached is not null)
        {
            TracePlanRoles(operation, listRole, list, simRoles, "hit", roleOverrides);
            return cached;
        }

        return BuildAndCacheResult(deckEntries, list, playExperience, trialsOverride, goals, roleOverrides,
            oracleTagRoles, simRoles, missingRoles, operation, listRole).Snapshot;
    }

    private CutLabSimulationResult BuildAndCacheResult(
        IReadOnlyList<DeckCardEntry> deckEntries,
        SimulationList list,
        string? playExperience,
        int? trialsOverride,
        CutLabGoalSettings? goals,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides,
        IOracleTagRoleIndexProvider? oracleTagRoles,
        CutLabSimRoles? simRoles,
        HashSet<string>? missingRoles,
        string operation,
        string listRole)
    {
        bool bypass = simRoles?.Degraded == true;
        Action<IReadOnlyList<SpellRequirement>>? trace = _logger.IsEnabled(LogLevel.Debug)
            ? spells => TracePlanRoles(operation, listRole, list, simRoles, bypass ? "bypass" : "miss", roleOverrides, spells)
            : null;
        CutLabSimulationResult result = _simulationResultBuilder(deckEntries, playExperience, trialsOverride, goals, roleOverrides,
            oracleTagRoles, simRoles, missingRoles, trace);
        if (!bypass)
        {
            _deltaCache.SetResult(list.Key, playExperience, trialsOverride, result, goals, roleOverrides: roleOverrides);
        }

        return result;
    }

    private void WarnMissingRoles(HashSet<string>? missingRoles)
    {
        if (missingRoles is { Count: > 0 })
        {
            _logger.LogWarning("Cut Lab simulation final roles were missing for {Cards}.",
                string.Join(", ", missingRoles.Order(StringComparer.Ordinal)));
        }
    }

    private void TracePlanRoles(
        string operation,
        string listRole,
        SimulationList list,
        CutLabSimRoles? simRoles,
        string cacheHit,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides,
        IReadOnlyList<SpellRequirement>? spells = null)
    {
        if (_logger.IsEnabled(LogLevel.Debug))
        {
            string keyHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(list.Key)))[..12];
            _logger.LogDebug(
                "Cut Lab sim plan roles {Operation} {ListRole} {RequestId} {Mode} {CacheHit} {CacheKey} {ListFingerprint} {Commanders} {Overrides} {Spells}",
                operation, listRole, Activity.Current?.TraceId.ToString() ?? "none", simRoles is null ? "legacy" : "final",
                cacheHit, keyHash, list.PoolKey, string.Join(", ", list.Commanders),
                roleOverrides is null ? string.Empty : System.Text.Json.JsonSerializer.Serialize(roleOverrides),
                spells is null ? string.Empty : string.Join('|', spells.Select(spell => $"{spell.Name}:{spell.PlanRoles}:{spell.IsInteractionSpell}")));
        }
    }

    private static IEnumerable<string> CommanderNames(IReadOnlyList<CutLabPoolCard> list) =>
        list.Where(card => card.IsCommander).Select(card => card.Name);

    private static SimulationList CreateAfterList(
        IReadOnlyList<DeckCardEntry> afterEntries,
        bool tagRolesEnabled,
        CutLabSimRoles? simRoles) =>
        new(CutLabResolvedCardCache.ComputePoolKey(afterEntries.Select(entry => (entry.Card.Name, entry.Quantity)).ToArray()),
            afterEntries.Where(entry => entry.IsCommander).Select(entry => entry.Card.Name).ToArray(), tagRolesEnabled, simRoles);

    private SimulationList GetCachedDeltaAfterList(
        IReadOnlyList<CutLabPoolCard> currentWorkingList,
        string candidateCardName,
        string currentPoolKey,
        bool tagRolesEnabled,
        CutLabSimRoles? simRoles)
    {
        _resolvedCardCache.TryGetLookup(currentPoolKey, out var cardsByName, logCacheEvent: false);
        var entries = currentWorkingList.Select(card => (
            Name: cardsByName?.GetValueOrDefault(CutLabCardNames.Normalize(card.Name))?.Name ?? card.Name,
            card.Quantity, card.IsCommander)).ToList();
        string candidateName = CutLabCardNames.Normalize(candidateCardName);
        int removedIndex = entries.FindIndex(entry => CutLabCardNames.Normalize(entry.Name) == candidateName);
        if (removedIndex >= 0)
        {
            entries.RemoveAt(removedIndex);
        }

        return new SimulationList(CutLabResolvedCardCache.ComputePoolKey(entries.Select(entry => (entry.Name, entry.Quantity)).ToArray()),
            entries.Where(entry => entry.IsCommander).Select(entry => entry.Name), tagRolesEnabled, simRoles);
    }

    private sealed class SimulationList
    {
        public SimulationList(string poolKey, IEnumerable<string> commanders, bool tagRolesEnabled, CutLabSimRoles? simRoles)
        {
            PoolKey = poolKey;
            Commanders = commanders;
            if (tagRolesEnabled || simRoles is not null)
            {
                string normalizedCommanders = string.Join(",", commanders.Select(CutLabCardNames.Normalize).Order(StringComparer.Ordinal));
                string tagSuffix = tagRolesEnabled ? "|tagRoles:on|cmd:" + normalizedCommanders : string.Empty;
                string rolesSuffix = simRoles is null ? string.Empty : "|simRoles:" + simRoles.Fingerprint + "|cmd:" + normalizedCommanders;
                Key = poolKey + tagSuffix + rolesSuffix;
            }
            else
            {
                Key = poolKey;
            }
        }

        public string PoolKey { get; }
        public IEnumerable<string> Commanders { get; }
        public string Key { get; }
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

    internal static ManabaseDeck TagPlanRoles(
        ManabaseDeck deck,
        IReadOnlyList<CardFact> facts,
        ManabaseMode mode,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? tagRolesByName,
        CutLabSimRoles? simRoles,
        HashSet<string>? missingRoles)
    {
        IReadOnlyDictionary<string, CardFact> factsByName = CutLabCardNames.ToLastWinsDictionary(
            facts,
            fact => fact.Name);
        if (simRoles is { } finalRoles)
        {
            (CardFact? Fact, IReadOnlyList<string>? RoleKeys) FindFinalRoleInputs(string cardName) =>
                factsByName.TryGetValue(CutLabCardNames.Normalize(cardName), out CardFact? fact)
                    ? (fact, finalRoles.RolesFor(cardName))
                    : (null, null);

            return deck with
            {
                Sources = deck.Sources.Select(source =>
                {
                    if (!source.IsLand)
                    {
                        return source;
                    }

                    var (fact, roleKeys) = FindFinalRoleInputs(source.Name);
                    if (fact is null || roleKeys is null || CutLabChannelLand.GetAbility(fact) is not { } channel)
                    {
                        return source;
                    }

                    var (_, interaction) = CutLabSimPlanRoleMapper.Map(roleKeys, fact.TypeLine, fact.IsInstantSpeed);
                    return interaction ? source with { InteractionManaValue = channel.ManaValue } : source;
                }).ToArray(),
                Spells = deck.Spells.Select(spell =>
                {
                    var (fact, roleKeys) = FindFinalRoleInputs(spell.Name);
                    if (fact is null)
                    {
                        return spell;
                    }

                    if (roleKeys is null)
                    {
                        missingRoles?.Add(spell.Name);
                        return spell with { PlanRoles = PlanRole.None, IsInteractionSpell = false, IsFinisher = false };
                    }

                    var (roles, interaction) = CutLabSimPlanRoleMapper.Map(
                        roleKeys, fact.TypeLine, fact.IsInstantSpeed, out bool payoffMeritPreGate);
                    return spell with
                    {
                        PlanRoles = roles,
                        IsInteractionSpell = interaction,
                        IsFinisher = payoffMeritPreGate,
                    };
                }).ToArray(),
            };
        }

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
                    PlanRole roles = PlanRoleClassifier.Classify(
                        fact, [], false, mode, out bool interactionMeritPreGate, out bool payoffMeritPreGate);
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

                    SpellRequirement classifiedSpell = spell with
                    {
                        PlanRoles = roles,
                        IsInteractionSpell = interactionMeritPreGate,
                        IsFinisher = payoffMeritPreGate,
                    };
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
