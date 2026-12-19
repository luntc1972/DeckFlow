using DeckFlow.Core.Analysis;
using DeckFlow.Core.Exporting;
using DeckFlow.Core.Knowledge.CardGrounding;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Core.Parsing;
using DeckFlow.Web.Models;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Manabase;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Processes Cut Lab intake requests into a rendered working-session result.</summary>
public interface ICutLabPageService
{
    /// <summary>Loads, validates, resolves, and serializes a Cut Lab working session.</summary>
    /// <param name="request">Current Cut Lab request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<CutLabProcessResult> ProcessAsync(CutLabRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Result of Cut Lab page processing.</summary>
public sealed record CutLabProcessResult
{
    /// <summary>Suggested deck archetype derived from final analysis context.</summary>
    public CutLabArchetypeSuggestion? ArchetypeSuggestion { get; init; }
    /// <summary>The resolved working-session state for the page.</summary>
    public CutLabState? State { get; init; }

    /// <summary>The serialized hidden-field JSON for the working session.</summary>
    public string? SerializedStateJson { get; init; }

    /// <summary>Non-commander pool count used by the 101-150 validation gate.</summary>
    public int CardCount { get; init; }

    /// <summary>Per-board counts used for shared breakdown rendering and validation.</summary>
    public BoardCounts BoardCounts { get; init; } = new();

    /// <summary>Commander banned-card names present in the rendered pool.</summary>
    public IReadOnlyList<string> BannedCardsPresent { get; init; } = [];

    /// <summary>True when the current pool has no banned cards.</summary>
    public bool IsLegal { get; init; }

    /// <summary>True when a commander must be selected manually before proceeding.</summary>
    public bool CommanderSelectionRequired { get; init; }

    /// <summary>Commander-eligible card choices shown when manual selection is required.</summary>
    public IReadOnlyList<string> CommanderChoices { get; init; } = [];

    /// <summary>Non-blocking warnings collected during processing.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>True when combo lookup completed successfully for this result.</summary>
    public bool ComboDataAvailable { get; init; }

    /// <summary>True when category lookup completed successfully for this result.</summary>
    public bool CategoryDataAvailable { get; init; }

    /// <summary>Commander trigger families activated for this deck.</summary>
    public IReadOnlyList<string> ActiveTriggerFamilies { get; init; } = [];

    /// <summary>Per-card structural role assignments keyed by card name.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> RoleAssignmentsByCardName { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Effective roles sourced from oracle tags, keyed by card name.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> TagSourcedRolesByCardName { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-card text and printing details keyed by rendered card name.</summary>
    public IReadOnlyDictionary<string, CutLabCardTextView> CardTextByCardName { get; init; } =
        new Dictionary<string, CutLabCardTextView>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-card combo badge state and disclosure context keyed by normalized card name.</summary>
    public IReadOnlyDictionary<string, CutLabComboBadgeView> ComboBadgeByCardName { get; init; } =
        new Dictionary<string, CutLabComboBadgeView>(CutLabCardNames.Comparer);

    /// <summary>Resolved role-floor rows, including default provenance and user overrides.</summary>
    public IReadOnlyList<CutLabResolvedFloor> ResolvedFloors { get; init; } = [];

    /// <summary>Computed structural findings for the current pool.</summary>
    public CutLabStructuralFindingsResult Findings { get; init; } =
        new([], ComboDataAvailable: false, CategoryDataAvailable: false);

    /// <summary>The current derived working-list round plan for the rendered state.</summary>
    public CutLabRoundPlan? RoundPlan { get; init; }

    /// <summary>The server-computed deltas for the next proposal on the rendered state.</summary>
    public CutLabProposalDeltas? InitialProposalDeltas { get; init; }

    /// <summary>The server-computed metric snapshot for the current derived working list.</summary>
    public CutLabMetricSnapshot? CurrentSnapshot { get; init; }

    internal CutLabSimulationResult? TransientBaseline { get; init; }

    /// <summary>Actual lands in the current working-pool simulation, when available.</summary>
    public int? CurrentActualLands { get; init; }

    /// <summary>Target lands in the current working-pool simulation, when available.</summary>
    public double? CurrentTargetLands { get; init; }

    /// <summary>True when the commander-aware floor defaults layer is enabled for this render.</summary>
    public bool CommanderFloorsEnabled { get; init; }

    /// <summary>User-facing error for a hard failure, null on success.</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>True when a result state is available for rendering.</summary>
    public bool HasResult { get; init; }

    /// <summary>Imported deck name, when available.</summary>
    public string? DeckName { get; init; }

    /// <summary>
    /// All known EDHREC commander themes for the resolved commander, ordered by deck count
    /// descending, for the plan panel's full checkbox list (not just the checked subset carried in
    /// <see cref="CutLabState.Intent"/>'s <c>PlanProfile</c>).
    /// </summary>
    public IReadOnlyList<CutLabCommanderTheme> AvailableCommanderThemes { get; init; } = [];

    /// <summary>True when the EDHREC commander-theme lookup for the plan panel was unavailable.</summary>
    public bool CommanderThemesUnavailable { get; init; }
}

/// <summary>Default Cut Lab page-service orchestrator.</summary>
internal sealed class CutLabPageService : ICutLabPageService
{
    /// <summary>
    /// Commander-aware role-floor defaults flag key: seeded OFF. When enabled, Cut Lab resolves
    /// the Phase 3 commander baseline layer and shows the Bracket/Commander floor columns; off =
    /// byte-identical to the pre-Phase-3 bracket-only surface.
    /// </summary>
    public const string CommanderFloorsFlagKey = "analysis.cut-lab.commander-floors";

    /// <summary>Warning shown for a stored session with no bracket scale marker.</summary>
    public const string LegacyBracketScaleNotice =
        "This Cut Lab session predates the December 2026 bracket scale. Re-check its bracket before saving.";

    private static readonly HashSet<string> AnalyzedBoards =
        new(StringComparer.OrdinalIgnoreCase) { "mainboard", "commander" };

    private static readonly string[] PreferredBoardOrder = ["commander", "mainboard", "sideboard", "maybeboard"];

    private readonly IDeckEntryLoader _deckEntryLoader;
    private readonly IScryfallCardResolver _cardResolver;
    private readonly ICommanderBanListService _banListService;
    private readonly IManabaseBaselineProvider? _manabaseBaseline;
    private readonly ICedhLandBaselineProvider? _cedhBaseline;
    private readonly IRoleFloorBaselineProvider? _roleFloorBaseline;
    private readonly ICutLabAnalysisContextBuilder _analysisContextBuilder;
    private readonly ICutLabSimulationService _simulationService;
    private readonly ICutLabSimMode? _simMode;
    private readonly ICutLabSimRolesProvider _simRolesProvider;
    private readonly ICutLabFloorResolver _floorResolver;
    private readonly IFeatureFlagCache? _featureFlags;
    private readonly ILogger<CutLabPageService> _logger;
    private readonly ICutLabPlanAffinityFactory _planAffinityFactory;
    private readonly IEdhrecCommanderThemeService _themeService;

    /// <summary>Creates the Cut Lab page service.</summary>
    /// <param name="deckEntryLoader">Deck loader for URL/paste imports.</param>
    /// <param name="cardResolver">Scryfall resolver for type-line lookup.</param>
    /// <param name="banListService">Commander banlist service.</param>
    /// <param name="manabaseBaseline">Optional bracket baseline dependency for structural analysis.</param>
    /// <param name="cedhBaseline">Optional cEDH commander baseline dependency for structural analysis.</param>
    /// <param name="roleFloorBaseline">Optional commander role-floor baseline dependency for structural analysis.</param>
    /// <param name="analysisContextBuilder">Optional shared builder for resolved-card, classification, and role-assignment analysis.</param>
    /// <param name="simulationService">Optional simulation service for baseline, current snapshot, and proposal-delta computation.</param>
    /// <param name="logger">Optional logger for non-blocking diagnostics.</param>
    /// <param name="featureFlags">Optional feature-flag cache for dark-launching commander-aware floor defaults.</param>
    /// <param name="floorResolver">Optional shared floor resolver used to re-derive defaults per request.</param>
    /// <param name="planAffinityFactory">Optional shared plan-affinity factory used to resolve the checked plan profile against the pool.</param>
    /// <param name="themeService">Optional EDHREC commander-theme source used to build the plan panel's theme list and resolve checked theme slugs.</param>
    /// <param name="simMode">Optional request-scoped final-roles flag.</param>
    /// <param name="simRolesProvider">Optional provider for original-pool simulator roles.</param>
    public CutLabPageService(
        IDeckEntryLoader deckEntryLoader,
        IScryfallCardResolver cardResolver,
        ICommanderBanListService banListService,
        IManabaseBaselineProvider? manabaseBaseline = null,
        ICedhLandBaselineProvider? cedhBaseline = null,
        IRoleFloorBaselineProvider? roleFloorBaseline = null,
        ICutLabAnalysisContextBuilder? analysisContextBuilder = null,
        ICutLabSimulationService? simulationService = null,
        ILogger<CutLabPageService>? logger = null,
        IFeatureFlagCache? featureFlags = null,
        ICutLabFloorResolver? floorResolver = null,
        ICutLabPlanAffinityFactory? planAffinityFactory = null,
        IEdhrecCommanderThemeService? themeService = null,
        ICutLabSimMode? simMode = null,
        ICutLabSimRolesProvider? simRolesProvider = null)
    {
        ArgumentNullException.ThrowIfNull(deckEntryLoader);
        ArgumentNullException.ThrowIfNull(cardResolver);
        ArgumentNullException.ThrowIfNull(banListService);

        _deckEntryLoader = deckEntryLoader;
        _cardResolver = cardResolver;
        _banListService = banListService;
        _manabaseBaseline = manabaseBaseline;
        _cedhBaseline = cedhBaseline;
        _roleFloorBaseline = roleFloorBaseline;
        CutLabResolvedCardCache sharedResolvedCardCache = new();
        _analysisContextBuilder = analysisContextBuilder
            // Why: test-only fallback; the DI path always injects the shared ScryfallReferenceResolver,
            // so this instance gets a private collection cache rather than the shared singleton.
            ?? new CutLabAnalysisContextBuilder(
                cardResolver,
                sharedResolvedCardCache,
                new ScryfallReferenceResolver(cardResolver, new ScryfallCollectionCardCache()),
                simMode: simMode);
        _simulationService = simulationService
            ?? NoOpCutLabSimulationService.Instance;
        _featureFlags = featureFlags;
        _logger = logger ?? NullLogger<CutLabPageService>.Instance;
        _floorResolver = floorResolver
            ?? new CutLabFloorResolver(_manabaseBaseline, _cedhBaseline, _roleFloorBaseline, _featureFlags);
        _planAffinityFactory = planAffinityFactory ?? NullCutLabPlanAffinityFactory.Instance;
        _themeService = themeService ?? NullEdhrecCommanderThemeService.Instance;
        _simMode = simMode;
        _simRolesProvider = simRolesProvider ?? new CutLabSimRolesProvider(_analysisContextBuilder);
    }

    /// <summary>
    /// Test-only probe for the DI guard that verifies the optional structural-analysis services are
    /// actually registered in the production container shape.
    /// </summary>
    internal bool HasStructuralAnalysisDependencies =>
        _manabaseBaseline is not null
        && _cedhBaseline is not null
        // Why: the provider itself is fail-open, but its absence from the container is a wiring defect,
        // not a degraded-data case, and the guard must keep those distinct.
        && _roleFloorBaseline is not null
        && !ReferenceEquals(_simulationService, NoOpCutLabSimulationService.Instance);

    /// <inheritdoc />
    public async Task<CutLabProcessResult> ProcessAsync(CutLabRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var warnings = new List<string>();
        var (_, _, _, deckSource) = DeckInputReconciler.Reconcile(
            request.DeckInputSource,
            request.DeckUrl,
            request.DeckText,
            request.DeckSource);

        if (string.IsNullOrWhiteSpace(deckSource))
        {
            return new CutLabProcessResult();
        }

        try
        {
            CutLabPoolValidator.ValidateSourceLength(deckSource.Length);
        }
        catch (InvalidOperationException exception)
        {
            return Error(exception.Message, warnings);
        }

        DeckSourceLoadResult load;
        try
        {
            load = await _deckEntryLoader.LoadFromSourceAsync(deckSource, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is DeckParseException or InvalidOperationException)
        {
            return Error(exception.Message, warnings);
        }
        catch (HttpRequestException exception)
        {
            return Error(UpstreamErrorMessageBuilder.BuildScryfallMessage(exception), warnings);
        }

        if (!string.IsNullOrWhiteSpace(load.FallbackNotice))
        {
            warnings.Add(load.FallbackNotice);
        }

        if (load.IncludedBoardsUnavailable)
        {
            string boards = request.IncludeSideboard == request.IncludeMaybeboard
                ? "sideboard and considering"
                : request.IncludeSideboard ? "sideboard" : "considering";
            warnings.Add($"Moxfield blocked this request, so {boards} cards were not loaded. Paste the Moxfield export text or use the DeckFlow Bridge extension to include them.");
        }

        var entries = ReflagInferredCommanders(load.Entries);
        IReadOnlySet<string> analyzedBoards = BuildAnalyzedBoards(request);
        var excludedEntries = entries.Where(entry => !analyzedBoards.Contains(entry.Board)).ToArray();
        BoardCounts excludedBoardCounts = CountBoards(excludedEntries);
        var boardSelection = new CutLabBoardSelection(
            request.IncludeSideboard,
            request.IncludeMaybeboard,
            load.IncludedBoardsUnavailable,
            excludedBoardCounts.SideboardCount,
            excludedBoardCounts.MaybeboardCount);
        List<DeckEntry> analyzedEntries = entries.Where(entry => analyzedBoards.Contains(entry.Board)).ToList();

        if (analyzedEntries.Count == 0)
        {
            return Error("No mainboard or commander cards were found in that deck.", warnings);
        }

        Task<(IReadOnlyList<string> Cards, Exception? Error)> banListTask = LoadBanListAsync(cancellationToken);
        List<ResolvedCutLabEntry> resolvedEntries;
        try
        {
            (resolvedEntries, _) = await ResolveEntriesAsync(analyzedEntries, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception)
        {
            return Error(UpstreamErrorMessageBuilder.BuildScryfallMessage(exception), warnings);
        }

        IReadOnlyList<CutLabPoolCard> resolutionPool = analyzedEntries
            .Select(entry => new CutLabPoolCard { Name = entry.Name, Quantity = entry.Quantity })
            .ToArray();
        if (_analysisContextBuilder.HasUnattemptedCards(resolutionPool))
        {
            // The builder records only names skipped after a swallowed transient failure. Re-resolve
            // the full pool so its known-missing cache continues to suppress confirmed typos.
            try
            {
                var (retriedEntries, oracleNamesByRequest) = await ResolveEntriesAsync(
                    analyzedEntries,
                    cancellationToken).ConfigureAwait(false);
                resolvedEntries = ReconcileResolvedEntries(resolvedEntries, retriedEntries.Select(entry => entry.Card), oracleNamesByRequest);
            }
            catch (HttpRequestException exception)
            {
                _logger.LogWarning(exception, "Cut Lab: recovery lookup failed; continuing with the initial resolution snapshot.");
            }
        }

        resolvedEntries = DeduplicateBoards(resolvedEntries, analyzedBoards);
        bool upperBoundValidationDeferred = _analysisContextBuilder.HasUnattemptedCards(resolutionPool);
        var commanderResolution = ResolveCommanderSelection(resolvedEntries, request.SelectedCommander);

        int nonCommanderCardCount;
        try
        {
            nonCommanderCardCount = ValidateAnalyzedPool(resolvedEntries, commanderResolution, boardSelection, !upperBoundValidationDeferred);
        }
        catch (InvalidOperationException exception)
        {
            return Error(exception.Message, warnings);
        }

        var priorState = CutLabStateSerializer.Deserialize(request.CutLabStateJson, request.Bracket);
        if (priorState.BracketScale is null)
        {
            warnings.Add(LegacyBracketScaleNotice);
        }

        EdhrecThemeResult planThemeResult = await CutLabSharedHelpers.FetchPlanThemeResultAsync(_themeService, _logger, commanderResolution.CommanderNames, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> initialCommanderNames = commanderResolution.CommanderNames;
        var (preAnalysisState, derivedWorkingList, analysisContext, finalResolvedCards, stillUnresolvedNames, poolKey) = await RunAnalysisPassAsync(priorState, resolvedEntries, commanderResolution.CommanderNames, request, planThemeResult, resolutionPool, cancellationToken).ConfigureAwait(false);

        List<ResolvedCutLabEntry> finalResolvedEntries = ReconcileResolvedEntries(resolvedEntries, finalResolvedCards, analysisContext.OracleNamesByRequest);
        bool recoveredDuringBuild = resolvedEntries.Zip(finalResolvedEntries, (before, after) => before.Card is null && after.Card is not null).Any(static recovered => recovered);
        if (recoveredDuringBuild)
        {
            finalResolvedEntries = DeduplicateBoards(finalResolvedEntries, analyzedBoards);
        }

        bool commanderIdentityChanged = false;
        if (upperBoundValidationDeferred || recoveredDuringBuild)
        {
            commanderResolution = ResolveCommanderSelection(finalResolvedEntries, request.SelectedCommander);
            commanderIdentityChanged = !initialCommanderNames.SequenceEqual(commanderResolution.CommanderNames, StringComparer.OrdinalIgnoreCase);
            if (commanderIdentityChanged)
            {
                // Why: final recovery can change commander identity, so theme validation must not
                // retain results fetched for the earlier commander resolution snapshot.
                planThemeResult = await CutLabSharedHelpers.FetchPlanThemeResultAsync(_themeService, _logger, commanderResolution.CommanderNames, cancellationToken).ConfigureAwait(false);
            }

            try
            {
                nonCommanderCardCount = ValidateAnalyzedPool(finalResolvedEntries, commanderResolution, boardSelection);
            }
            catch (InvalidOperationException exception)
            {
                return Error(exception.Message, warnings);
            }
        }

        if (recoveredDuringBuild || commanderIdentityChanged)
        {
            // Why: BuildAsync recovery or a final commander change can invalidate every
            // commander-dependent value retained from the earlier resolution snapshot.
            resolvedEntries = finalResolvedEntries;

            (preAnalysisState, derivedWorkingList, analysisContext, finalResolvedCards, stillUnresolvedNames, poolKey) = await RunAnalysisPassAsync(priorState, resolvedEntries, commanderResolution.CommanderNames, request, planThemeResult, resolutionPool, cancellationToken).ConfigureAwait(false);
        }

        // W-1 (round-1 review): a swallowed transient lookup failure leaves a card with no facts --
        // its land counts, role assignment, and commander detection can silently be wrong.
        // Surface incomplete facts in the Cut Lab warnings shown to the user.
        if (stillUnresolvedNames.Count > 0)
        {
            warnings.Add(BuildUnresolvedCardsWarning(stillUnresolvedNames));
        }

        IReadOnlyList<string> bannedCardsPresent = await ResolveBannedCardsPresentAsync(resolvedEntries, banListTask).ConfigureAwait(false);
        string? identityWarning = BuildCommanderIdentityWarning(resolvedEntries, commanderResolution.CommanderNames, finalResolvedCards);
        if (identityWarning is not null)
        {
            warnings.Add(identityWarning);
        }

        bool commanderFloorsEnabled = IsFlagOn(CommanderFloorsFlagKey);
        CutLabState floorResolutionState = CutLabFloorRules.ClampFloors(
            preAnalysisState with { RoleFloors = priorState.RoleFloors },
            preAnalysisState.Intent.Bracket);
        IReadOnlyList<CutLabResolvedFloor> resolvedFloors = _floorResolver.Resolve(
            floorResolutionState,
            analysisContext.CommanderManaValue,
            commanderResolution.CommanderNames);
        IReadOnlyDictionary<string, int> floorByRole = resolvedFloors.ToDictionary(
            floor => floor.Role,
            floor => floor.Floor,
            StringComparer.OrdinalIgnoreCase);
        var state = preAnalysisState with
        {
            RoleFloors = resolvedFloors
                .Where(floor => floor.IsUserSet)
                .Select(floor => new CutLabRoleFloor
                {
                    Role = floor.Role,
                    Floor = floor.Floor,
                    IsUserSet = true,
                })
                .ToArray(),
        };

        if (state.OriginalEntries.Count == 0)
        {
            state = state with
            {
                OriginalEntries = resolvedEntries
                    .Select(static entry => new CutLabOriginalEntry
                    {
                        Name = entry.Name,
                        Quantity = entry.Quantity,
                        Board = entry.Source.Board,
                        SetCode = entry.Source.SetCode,
                        CollectorNumber = entry.Source.CollectorNumber,
                        Category = entry.Source.Category,
                    })
                    .ToArray(),
            };
        }

        CutLabPlanProfile? planProfile = state.Intent.PlanProfile;
        IReadOnlyList<CutLabAnalyzedCard> analyzedCards = analysisContext.AnalyzedCards;
        IReadOnlyList<string> commanderNames = commanderResolution.CommanderNames;
        // Why: EDHREC affinity inputs are stable; let its request overlap the throttled baseline build.
        Task<CutLabPlanAffinityFactoryResult> planAffinitiesTask = _planAffinityFactory.BuildAsync(
            planProfile,
            analyzedCards,
            commanderNames,
            cancellationToken);

        bool flagOn = _simMode?.FinalRolesOn == true;
        CutLabSimRoles? simRoles = flagOn ? CutLabSimRoles.From(analysisContext) : null;
        string? expectedStamp = null;
        CutLabSimulationResult? transientBaseline = null;

        if (!flagOn && state.BaselineRoleSource is not null)
        {
            state = ClearBaseline(state);
        }

        if (flagOn || state.BaselineSnapshot is null)
        {
            try
            {
                CutLabSimRoles? poolRoles = simRoles;
                if (flagOn)
                {
                    string fullPoolKey = CutLabResolvedCardCache.ComputePoolKey(state.Pool);
                    if (!string.Equals(poolKey, fullPoolKey, StringComparison.Ordinal))
                    {
                        poolRoles = await _simRolesProvider.BuildAsync(
                            state.Pool,
                            request.PlayExperience,
                            commanderNames,
                            state.RoleOverrides,
                            preResolvedCards: finalResolvedCards,
                            poolKey: fullPoolKey,
                            cancellationToken: cancellationToken).ConfigureAwait(false);
                    }

                    if (poolRoles is { Degraded: false })
                    {
                        expectedStamp = poolRoles.BaselineStampFor(
                            state.Pool, commanderNames, CutLabRoleAssigner.ResolveMode(request.PlayExperience), state.Goals);
                    }
                }

                if (state.BaselineSnapshot is null
                    || (flagOn && (expectedStamp is null || state.BaselineRoleSource != expectedStamp)))
                {
                    if (flagOn)
                    {
                        state = ClearBaseline(state);
                    }

                    CutLabSimulationResult baselineResult = await _simulationService.BuildSnapshotResult(
                        state.Pool,
                        request.PlayExperience,
                        trialsOverride: null,
                        poolKey: null,
                        goals: state.Goals,
                        roleOverrides: state.RoleOverrides,
                        simRoles: poolRoles,
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                    state = state with
                    {
                        Pool = CutLabSimulationResult.ApplySimulationCardData(state.Pool, baselineResult.CastabilityByCardName),
                    };

                    if (poolRoles is { Degraded: true })
                    {
                        transientBaseline = baselineResult;
                    }
                    else
                    {
                        state = state with
                        {
                            BaselineSnapshot = baselineResult.Snapshot,
                            BaselineActualLands = baselineResult.ActualLands,
                            BaselineTargetLands = baselineResult.TargetLands,
                            BaselineRoleSource = expectedStamp,
                        };
                    }
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                if (flagOn)
                {
                    state = ClearBaseline(state);
                }

                _logger.LogWarning(exception, "Cut Lab: baseline snapshot failed; continuing without D-12 baseline.");
                warnings.Add("Baseline snapshot unavailable right now - continuing without original-pool metrics.");
            }
        }

        CutLabPlanAffinityFactoryResult planAffinityResult = await planAffinitiesTask.ConfigureAwait(false);
        IReadOnlyDictionary<string, CutLabPlanAffinity>? planAffinities = planAffinityResult.Affinities;
        (bool twinsEnabled, bool provenEquivalenceEnabled) = CutLabStructuralFindings.ReadFlags(_featureFlags?.Snapshot());
        (CutLabStructuralFindingsResult findings, CutLabRoundPlan roundPlan) = CutLabCutRoundEngine.BuildFindingsAndRoundPlan(
            derivedWorkingList,
            analysisContext,
            floorByRole,
            state.Decisions,
            twinsEnabled,
            planAffinities: planAffinities,
            checkedCommanderThemesAvailable: planAffinityResult.CheckedCommanderThemesAvailable,
            provenEquivalenceEnabled: provenEquivalenceEnabled);

        CutLabMetricSnapshot? currentSnapshot = null;
        int? currentActualLands = null;
        double? currentTargetLands = null;
        if (state.Decisions.Count == 0
            && state.QuantityAdjustments.Count == 0
            && (flagOn
                ? expectedStamp is not null && state.BaselineRoleSource == expectedStamp
                : state.BaselineRoleSource is null)
            && state.BaselineSnapshot is { } baseline
            && baseline.Metrics.All(metric => CutLabGoalRules.MatchesGoalTurn(metric, state.Goals)))
        {
            currentSnapshot = baseline;
            currentActualLands = state.BaselineActualLands;
            currentTargetLands = state.BaselineTargetLands;
        }
        else
        {
            try
            {
                CutLabSimulationResult currentResult = await _simulationService.BuildSnapshotResult(
                    derivedWorkingList,
                    request.PlayExperience,
                    trialsOverride: ICutLabSimulationService.InLoopTrials,
                    poolKey: poolKey,
                    goals: state.Goals,
                    roleOverrides: state.RoleOverrides,
                    simRoles: simRoles,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                currentSnapshot = currentResult.Snapshot;
                currentActualLands = currentResult.ActualLands;
                currentTargetLands = currentResult.TargetLands;
                state = state with
                {
                    Pool = CutLabSimulationResult.ApplySimulationCardData(state.Pool, currentResult.CastabilityByCardName),
                };
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(exception, "Cut Lab: current working snapshot failed; continuing without current metrics.");
                warnings.Add("Current working snapshot unavailable right now - continuing without live metrics.");
            }
        }

        CutLabProposalDeltas? initialProposalDeltas = null;
        if (roundPlan.NextProposal is not null)
        {
            try
            {
                initialProposalDeltas = await _simulationService.ComputeProposalDeltas(
                    derivedWorkingList,
                    roundPlan.NextProposal.CardName,
                    request.PlayExperience,
                    trialsOverride: ICutLabSimulationService.InLoopTrials,
                    poolKey: poolKey,
                    goals: state.Goals,
                    roleOverrides: state.RoleOverrides,
                    simRoles: simRoles,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(exception, "Cut Lab: proposal deltas failed for {CardName}; continuing without deltas.", roundPlan.NextProposal.CardName);
                warnings.Add("Proposal delta preview unavailable right now - continuing without cut-impact metrics.");
            }
        }

        string serializedStateJson;
        try
        {
            serializedStateJson = CutLabStateSerializer.Serialize(state);
        }
        catch (InvalidOperationException exception)
        {
            return Error(exception.Message, warnings);
        }

        IReadOnlyDictionary<string, CutLabCardTextView> cardTextByCardName = BuildCardTextByCardName(state.Pool, finalResolvedCards);
        IReadOnlyDictionary<string, CutLabComboBadgeView> comboBadgeByCardName = BuildComboBadgeByCardName(
            analysisContext.Classification.CardComboMembership);

        CutLabArchetypeSuggestion? archetypeSuggestion = null;
        try
        {
            archetypeSuggestion = CutLabArchetypeSuggester.Suggest(analysisContext.AnalyzedCards, analysisContext.Classification, planThemeResult.Themes);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Could not suggest Cut Lab deck archetype");
        }

        return new CutLabProcessResult
        {
            State = state,
            SerializedStateJson = serializedStateJson,
            CardCount = nonCommanderCardCount,
            BoardCounts = CountBoards(excludedEntries.Concat(resolvedEntries.Select(entry => entry.Source))),
            BannedCardsPresent = bannedCardsPresent,
            IsLegal = bannedCardsPresent.Count == 0,
            CommanderSelectionRequired = commanderResolution.SelectionRequired,
            CommanderChoices = commanderResolution.CommanderChoices,
            Warnings = warnings,
            ComboDataAvailable = analysisContext.Classification.ComboDataAvailable,
            CategoryDataAvailable = analysisContext.Classification.CategoryDataAvailable,
            RoleAssignmentsByCardName = analysisContext.RolesByCardName,
            TagSourcedRolesByCardName = analysisContext.TagSourcedRolesByCardName,
            ActiveTriggerFamilies = analysisContext.ActiveTriggerFamilies,
            CardTextByCardName = cardTextByCardName,
            ComboBadgeByCardName = comboBadgeByCardName,
            ResolvedFloors = resolvedFloors,
            Findings = findings,
            RoundPlan = roundPlan,
            InitialProposalDeltas = initialProposalDeltas,
            CurrentSnapshot = currentSnapshot,
            TransientBaseline = transientBaseline,
            CurrentActualLands = currentActualLands,
            CurrentTargetLands = currentTargetLands,
            CommanderFloorsEnabled = commanderFloorsEnabled,
            HasResult = true,
            DeckName = load.DeckName,
            AvailableCommanderThemes = planThemeResult.Themes,
            CommanderThemesUnavailable = planThemeResult.IsUnavailable,
            ArchetypeSuggestion = archetypeSuggestion,
        };
    }

    private sealed record AnalysisPass(
        CutLabState PreAnalysisState,
        IReadOnlyList<CutLabPoolCard> DerivedWorkingList,
        CutLabAnalysisContext AnalysisContext,
        IReadOnlyList<ScryfallCardData> FinalResolvedCards,
        IReadOnlyList<string> StillUnresolvedNames,
        string PoolKey);

    private static CutLabState ClearBaseline(CutLabState state) => state with
    {
        BaselineSnapshot = null,
        BaselineActualLands = null,
        BaselineTargetLands = null,
        BaselineRoleSource = null,
    };

    private async Task<AnalysisPass> RunAnalysisPassAsync(
        CutLabState priorState,
        IReadOnlyList<ResolvedCutLabEntry> resolvedEntries,
        IReadOnlyList<string> commanderNames,
        CutLabRequest request,
        EdhrecThemeResult planThemeResult,
        IReadOnlyList<CutLabPoolCard> resolutionPool,
        CancellationToken cancellationToken)
    {
        CutLabState preAnalysisState = CutLabLockRules.EnforceCommanderLock(
            BuildState(priorState, resolvedEntries, commanderNames, request, planThemeResult));
        IReadOnlyList<CutLabPoolCard> derivedWorkingList = CutLabWorkingList.Derive(preAnalysisState.Pool, preAnalysisState.Decisions, preAnalysisState.QuantityAdjustments);
        IReadOnlyList<ScryfallCardData> preResolvedCards = resolvedEntries
            .Select(entry => entry.Card)
            .Where(card => card is not null)
            .Cast<ScryfallCardData>()
            .ToArray();
        IReadOnlyList<string> unresolvedEntryNames = resolvedEntries
            .Where(entry => entry.Card is null)
            .Select(entry => entry.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        _analysisContextBuilder.PrimeResolvedCardsCache(
            derivedWorkingList,
            preResolvedCards,
            unresolvedEntryNames,
            resolutionPool);

        string poolKey = CutLabResolvedCardCache.ComputePoolKey(derivedWorkingList);
        CutLabAnalysisContext analysisContext = await _analysisContextBuilder.BuildAsync(
            derivedWorkingList,
            request.PlayExperience,
            commanderNames,
            preAnalysisState.Decisions.Count == 0 ? null : preResolvedCards,
            poolKey: poolKey,
            cancellationToken).ConfigureAwait(false);
        analysisContext = CutLabRoleOverrideApplier.Apply(analysisContext, preAnalysisState.RoleOverrides);

        // Why the union, and why this sits AFTER BuildAsync rather than before it:
        // B-1 deliberately leaves a swallowed 429's casualties re-attemptable, so BuildAsync retries
        // them inside this same request -- and at the 500ms pacing floor a transient 429 has usually
        // cleared by then, making recovery the EXPECTED path rather than a corner case. Deriving the
        // warning and the card text from the first-pass snapshot alone therefore tells the user a
        // card could not be looked up, and drops its card text, for a card that resolved seconds ago.
        // The union (not a swap) is required because BuildAsync resolves derivedWorkingList, which
        // excludes already-cut cards, while the card-text map covers the FULL pool -- swapping would
        // lose text for every cut card. ToLastWinsDictionary gives the fresher entry precedence.
        IReadOnlyList<ScryfallCardData> finalResolvedCards = preResolvedCards
            .Concat(analysisContext.ResolvedCards)
            .ToArray();
        IReadOnlyDictionary<string, ScryfallCardData> resolvedAfterBuild = CutLabCardNames.ToLastWinsDictionary(
            analysisContext.ResolvedCards,
            card => card.Name);
        IReadOnlyList<string> stillUnresolvedNames = unresolvedEntryNames
            .Where(name => FindResolvedEntryCard(name, resolvedAfterBuild, analysisContext.OracleNamesByRequest) is null)
            .ToArray();

        return new AnalysisPass(preAnalysisState, derivedWorkingList, analysisContext, finalResolvedCards, stillUnresolvedNames, poolKey);
    }

    // True only when the named flag exists in the snapshot AND is enabled. Fail-safe OFF: a missing
    // key returns false (unlike IFeatureFlagCache.IsEnabled, which defaults missing keys ON).
    private bool IsFlagOn(string key)
        => _featureFlags.IsExplicitlyEnabled(key);

    private async Task<(List<ResolvedCutLabEntry> Entries, IReadOnlyDictionary<string, string> OracleNamesByRequest)> ResolveEntriesAsync(
        IReadOnlyList<DeckEntry> entries,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<CutLabPoolCard> cacheLookupPool = entries
            .Select(entry => new CutLabPoolCard
            {
                Name = entry.Name,
                Quantity = entry.Quantity,
            })
            .ToArray();

        // Why (B-1, round-1 review): ResolvePoolCardsAsync reads the same CutLabResolvedCardCache
        // internally and only issues Scryfall calls for names in neither the cached cards nor the
        // cached known-missing set, so this costs no extra network work on a fully-cached pool --
        // while the removed TryGetCachedResolvedCards branch returned ANY cached entry, including
        // one whose gaps were never attempted, which is what made a rate-limited import permanent
        // for 30 minutes instead of retryable.
        CutLabPoolResolution resolution = await _analysisContextBuilder.ResolvePoolCardsAsync(
            cacheLookupPool,
            failOpenOnLookupErrors: false,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        IReadOnlyDictionary<string, ScryfallCardData> cachedCardsByName = CutLabCardNames.ToLastWinsDictionary(
            resolution.Cards,
            card => card.Name);

        var resolvedEntries = new List<ResolvedCutLabEntry>(entries.Count);

        foreach (DeckEntry entry in entries)
        {
            resolvedEntries.Add(new ResolvedCutLabEntry(entry, FindResolvedEntryCard(entry.Name, cachedCardsByName, resolution.OracleNamesByRequest)));
        }

        return (resolvedEntries, resolution.OracleNamesByRequest);
    }

    private static ScryfallCardData? FindResolvedEntryCard(
        string name,
        IReadOnlyDictionary<string, ScryfallCardData> cardsByName,
        IReadOnlyDictionary<string, string> oracleNamesByRequest)
    {
        string requestName = CutLabCardNames.Normalize(name);
        return cardsByName.GetValueOrDefault(requestName)
            ?? (oracleNamesByRequest.TryGetValue(requestName, out string? oracleName)
                ? cardsByName.GetValueOrDefault(CutLabCardNames.Normalize(oracleName))
                : null);
    }

    private static List<ResolvedCutLabEntry> ReconcileResolvedEntries(
        IReadOnlyList<ResolvedCutLabEntry> entries,
        IEnumerable<ScryfallCardData?> recoveredCards,
        IReadOnlyDictionary<string, string> oracleNamesByRequest)
    {
        IReadOnlyDictionary<string, ScryfallCardData> recoveredCardsByName = CutLabCardNames.ToLastWinsDictionary(
            recoveredCards.Where(card => card is not null).Cast<ScryfallCardData>(),
            card => card.Name);
        return entries
            .Select(entry => FindResolvedEntryCard(entry.Name, recoveredCardsByName, oracleNamesByRequest) is { } card
                ? entry with { Card = card }
                : entry)
            .ToList();
    }

    private static string? BuildCommanderIdentityWarning(
        IReadOnlyList<ResolvedCutLabEntry> resolvedEntries,
        IReadOnlyList<string> commanderNames,
        IReadOnlyList<ScryfallCardData> finalResolvedCards)
    {
        IReadOnlyDictionary<string, ScryfallCardData> resolvedByName = CutLabCardNames.ToLastWinsDictionary(
            finalResolvedCards,
            card => card.Name);
        IReadOnlySet<string>? commanderIdentity = CommanderIdentityUnion.From(
            commanderNames.Select(name => resolvedByName.TryGetValue(CutLabCardNames.Normalize(name), out ScryfallCardData? card) ? card.ColorIdentity : null));
        if (commanderIdentity is null)
        {
            return null;
        }

        HashSet<string> commanders = commanderNames.Select(CutLabCardNames.Normalize).ToHashSet(CutLabCardNames.Comparer);
        var illegalEntries = resolvedEntries
            .Where(entry => !commanders.Contains(CutLabCardNames.Normalize(entry.Name))
                && resolvedByName.TryGetValue(CutLabCardNames.Normalize(entry.Name), out ScryfallCardData? card)
                && CommanderIdentityCheck.IsWithinCommanderIdentity(card.ColorIdentity, commanderIdentity) == CommanderIdentityCheckResult.Illegal)
            .ToArray();
        string[] illegalNames = illegalEntries
            .Select(entry => entry.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (illegalNames.Length == 0)
        {
            return null;
        }

        string colors = commanderIdentity.Count == 0
            ? "colorless"
            : string.Concat(CardGroundingRules.ColoredManaPips.Where(color => commanderIdentity.Contains(color.ToString())));
        return $"{illegalEntries.Sum(entry => entry.Quantity)} card(s) outside your commanders' color identity ({colors}): {string.Join("; ", illegalNames)}.";
    }

    /// <summary>
    /// Builds the user-facing degraded-import warning (W-1, round-1 review) for cards whose facts
    /// could not be looked up. Names up to five affected cards and rolls up the remainder as "and N
    /// more" so the string cannot grow unbounded. Deliberately plain: no HTTP status codes, no
    /// Scryfall internals, no mention of rate limiting -- only the consequence in the user's terms.
    /// </summary>
    private static string BuildUnresolvedCardsWarning(IReadOnlyList<string> unresolvedEntryNames)
    {
        const int MaxNamedCards = 5;
        List<string> namedCards = unresolvedEntryNames.Take(MaxNamedCards).ToList();
        int remainder = unresolvedEntryNames.Count - namedCards.Count;
        if (remainder > 0)
        {
            namedCards.Add($"and {remainder} more");
        }

        string cardList = string.Join(", ", namedCards);

        // Why: vary only the words that actually differ. Spelling the whole sentence out per branch
        // means a copy-edit can land on one arm and silently ship two different messages by count.
        bool singular = unresolvedEntryNames.Count == 1;
        string subject = singular ? "1 card" : $"{unresolvedEntryNames.Count} cards";
        string pronoun = singular ? "it" : "them";
        return $"{subject} could not be looked up ({cardList}) - land counts, role assignments, and commander detection may be wrong for {pronoun}.";
    }

    private static List<DeckEntry> ReflagInferredCommanders(List<DeckEntry> entries)
    {
        IReadOnlyList<string> commanderNames = CommanderInference.InferLeadingCommanderNames(entries);
        if (commanderNames.Count == 0)
        {
            return entries;
        }

        var commanderNameSet = commanderNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return entries
            .Select(entry => commanderNameSet.Contains(entry.Name)
                && !string.Equals(entry.Board, "sideboard", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(entry.Board, "maybeboard", StringComparison.OrdinalIgnoreCase)
                ? entry with { Board = "commander" }
                : entry)
            .ToList();
    }

    private static CommanderResolution ResolveCommanderSelection(
        IReadOnlyList<ResolvedCutLabEntry> entries,
        string? selectedCommander)
    {
        var commanderChoices = new List<string>();
        var seenChoices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool selectedCommanderSupplied = !string.IsNullOrWhiteSpace(selectedCommander);
        string? normalizedSelectedCommander = selectedCommanderSupplied ? selectedCommander!.Trim() : null;

        foreach (ResolvedCutLabEntry entry in entries)
        {
            bool eligible = CommanderEligibility.IsEligible(entry.TypeLine, oracleText: null);
            if (eligible && seenChoices.Add(entry.Name))
            {
                commanderChoices.Add(entry.Name);
            }
        }

        if (selectedCommanderSupplied)
        {
            var selected = entries.FirstOrDefault(entry =>
                (string.Equals(entry.Name, normalizedSelectedCommander, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(entry.Source.Name, normalizedSelectedCommander, StringComparison.OrdinalIgnoreCase))
                && CommanderEligibility.IsEligible(entry.TypeLine, oracleText: null));
            if (selected is not null)
            {
                return new CommanderResolution([selected.Name], commanderChoices, false);
            }
        }

        var validatedFlaggedCommanders = entries
            .Where(entry => entry.IsCommander && CommanderEligibility.IsEligible(entry.TypeLine, oracleText: null))
            .Select(entry => entry.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (validatedFlaggedCommanders.Length > 0)
        {
            return new CommanderResolution(validatedFlaggedCommanders, commanderChoices, false);
        }

        if (commanderChoices.Count > 0)
        {
            return new CommanderResolution([], commanderChoices, true, HasEligibleChoices: true);
        }

        var fallbackChoices = entries
            .Select(entry => entry.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new CommanderResolution([], fallbackChoices, fallbackChoices.Length > 0);
    }

    private static int ValidateAnalyzedPool(
        IReadOnlyList<ResolvedCutLabEntry> entries,
        CommanderResolution commanderResolution,
        CutLabBoardSelection boardSelection,
        bool validateMaximum = true)
    {
        var commanderNames = commanderResolution.CommanderNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        int mainboardCount = 0;
        int sideboardCount = 0;
        int maybeboardCount = 0;
        foreach (ResolvedCutLabEntry entry in entries)
        {
            if (commanderNames.Contains(entry.Name))
            {
                continue;
            }

            if (string.Equals(entry.Source.Board, "sideboard", StringComparison.OrdinalIgnoreCase))
            {
                sideboardCount += entry.Quantity;
            }
            else if (string.Equals(entry.Source.Board, "maybeboard", StringComparison.OrdinalIgnoreCase))
            {
                maybeboardCount += entry.Quantity;
            }
            else
            {
                mainboardCount += entry.Quantity;
            }
        }

        var counts = new BoardCounts
        {
            MainboardCount = mainboardCount,
            SideboardCount = sideboardCount,
            MaybeboardCount = maybeboardCount,
        };
        int total = mainboardCount + sideboardCount + maybeboardCount;
        // Why: the picker accepts one commander. A pair must be marked in the Commander section.
        bool fitsAfterSelection = commanderResolution.HasEligibleChoices && total == CutLabPoolValidator.MaxPoolCards + 1;
        CutLabPoolValidator.ValidateCardCount(
            total,
            counts,
            validateMaximum: validateMaximum && !fitsAfterSelection,
            commanderResolved: commanderNames.Count > 0,
            boardSelection: boardSelection);
        return total;
    }

    private static IReadOnlySet<string> BuildAnalyzedBoards(CutLabRequest request)
    {
        if (!request.IncludeSideboard && !request.IncludeMaybeboard)
        {
            return AnalyzedBoards;
        }

        var boards = new HashSet<string>(AnalyzedBoards, StringComparer.OrdinalIgnoreCase);
        if (request.IncludeSideboard)
        {
            boards.Add("sideboard");
        }

        if (request.IncludeMaybeboard)
        {
            boards.Add("maybeboard");
        }

        return boards;
    }

    private static List<ResolvedCutLabEntry> DeduplicateBoards(
        List<ResolvedCutLabEntry> entries,
        IReadOnlySet<string> analyzedBoards)
    {
        if (analyzedBoards.Count == AnalyzedBoards.Count)
        {
            return entries;
        }

        // Keep quantities and printings from the highest-priority included board.
        var preferredBoards = new Dictionary<string, string>(CutLabCardNames.Comparer);
        foreach (string board in PreferredBoardOrder)
        {
            foreach (ResolvedCutLabEntry entry in entries)
            {
                if (string.Equals(entry.Source.Board, board, StringComparison.OrdinalIgnoreCase))
                {
                    preferredBoards.TryAdd(CutLabCardNames.Normalize(entry.Name), board);
                }
            }
        }

        return entries.FindAll(entry => string.Equals(
            entry.Source.Board,
            preferredBoards[CutLabCardNames.Normalize(entry.Name)],
            StringComparison.OrdinalIgnoreCase));
    }

    private static BoardCounts CountBoards(IEnumerable<DeckEntry> entries)
    {
        int mainboardCount = 0;
        int sideboardCount = 0;
        int maybeboardCount = 0;

        foreach (DeckEntry entry in entries)
        {
            if (string.Equals(entry.Board, "mainboard", StringComparison.OrdinalIgnoreCase))
            {
                mainboardCount += entry.Quantity;
            }
            else if (string.Equals(entry.Board, "sideboard", StringComparison.OrdinalIgnoreCase))
            {
                sideboardCount += entry.Quantity;
            }
            else if (string.Equals(entry.Board, "maybeboard", StringComparison.OrdinalIgnoreCase))
            {
                maybeboardCount += entry.Quantity;
            }
        }

        return new BoardCounts
        {
            MainboardCount = mainboardCount,
            SideboardCount = sideboardCount,
            MaybeboardCount = maybeboardCount,
        };
    }

    private static CutLabState BuildState(
        CutLabState priorState,
        IReadOnlyList<ResolvedCutLabEntry> resolvedEntries,
        IReadOnlyList<string> commanderNames,
        CutLabRequest request,
        EdhrecThemeResult planThemeResult)
    {
        var priorCards = priorState.Pool
            .GroupBy(card => CutLabCardNames.Normalize(card.Name), CutLabCardNames.Comparer)
            .ToDictionary(group => group.Key, group => group.Last(), CutLabCardNames.Comparer);
        var commanderNameSet = commanderNames
            .Select(CutLabCardNames.Normalize)
            .ToHashSet(CutLabCardNames.Comparer);

        // Why: simulation and decisions address one pool row per Oracle card. Original entries
        // retain their individual boards and printings for export.
        var pool = resolvedEntries
            .GroupBy(entry => CutLabCardNames.Normalize(entry.Name), CutLabCardNames.Comparer)
            .Select(group =>
            {
                ResolvedCutLabEntry entry = group.First();
                string normalizedName = group.Key;
                bool isCommander = commanderNameSet.Contains(normalizedName);
                priorCards.TryGetValue(normalizedName, out CutLabPoolCard? priorCard);
                return new CutLabPoolCard
                {
                    Name = entry.Name,
                    Quantity = group.Sum(item => item.Quantity),
                    TypeLine = entry.TypeLine,
                    IsCommander = isCommander,
                    IsLocked = !isCommander && priorCard is not null ? priorCard.IsLocked : isCommander,
                    PackageId = !isCommander && priorCard is not null ? priorCard.PackageId : null,
                    LastKnownCmc = priorCard?.LastKnownCmc,
                    LastKnownCastPercent = priorCard?.LastKnownCastPercent,
                };
            })
            .ToArray();

        CutLabPlanProfile planProfile = BuildPlanProfile(request, priorState.Intent.PlanProfile, planThemeResult);
        (CutLabGoalSettings goals, _, bool? goalsCustomized) = CutLabArchetypeGoalRules.Apply(
            priorState.Goals,
            priorState.Intent.PlanProfile?.Archetype,
            planProfile.Archetype,
            goalsCustomized: priorState.GoalsCustomized);

        return new CutLabState
        {
            BracketScale = priorState.BracketScale,
            Commander = commanderNames.Count == 0 ? string.Empty : commanderNames[0],
            Pool = pool,
            Packages = priorState.Packages,
            Decisions = priorState.Decisions,
            QuantityAdjustments = priorState.QuantityAdjustments,
            // Why: This is the only production state construction; without this ProcessAsync drops overrides.
            RoleOverrides = CutLabRoleOverrideRules.Sanitize(priorState.RoleOverrides, pool, commanderNames),
            OriginalEntries = priorState.OriginalEntries,
            Goals = goals,
            GoalsCustomized = goalsCustomized,
            BaselineSnapshot = priorState.BaselineSnapshot,
            BaselineRoleSource = priorState.BaselineRoleSource,
            BaselineActualLands = priorState.BaselineActualLands,
            BaselineTargetLands = priorState.BaselineTargetLands,
            // Why: Floors are re-derived per request against the freshly resolved commander, so
            // this pre-analysis state deliberately carries none; ProcessAsync re-applies
            // priorState.RoleFloors at line 468 during floor resolution.
            RoleFloors = [],
            Intent = new CutLabIntent
            {
                PrimaryPlan = request.PrimaryPlan,
                SecondaryPlan = string.IsNullOrWhiteSpace(request.SecondaryPlan) ? null : request.SecondaryPlan,
                PlanProfile = planProfile,
                Bracket = request.Bracket,
                PlayExperience = request.PlayExperience,
                IncludeSideboard = request.IncludeSideboard,
                IncludeMaybeboard = request.IncludeMaybeboard,
            },
        };
    }

    // Why: PlanProfile == null means "the plan panel has never been presented for this session" and
    // is the only signal that authorizes the top-three default preselection (PLPR-02). Once a
    // profile exists — even an intentionally empty one — a request that carries no PlanThemes means
    // the user cleared every box, not that defaults should be re-applied (D-1 in the plan doc).
    private static CutLabPlanProfile BuildPlanProfile(
        CutLabRequest request,
        CutLabPlanProfile? priorProfile,
        EdhrecThemeResult planThemeResult)
        => BuildPlanProfile(request.PlanStrategies ?? [], request.PlanThemes ?? [], request.PlanArchetype, priorProfile, planThemeResult);

    /// <summary>
    /// Filters posted strategy and theme slugs into a validated <see cref="CutLabPlanProfile"/> — shared by
    /// the intake form projection above and the <c>/api/cut-lab/plan-apply</c> round trip, which posts the
    /// checked slugs already embedded in the client-carried session state rather than in a
    /// <see cref="CutLabRequest"/>. Strategy slugs are dropped unless they resolve against
    /// <c>DeckPlanStrategyCatalog</c>; theme slugs are dropped unless they resolve against the commander's
    /// EDHREC-fetched theme list, which also supplies the authoritative display name and deck count for any
    /// slug that survives (T-08-07-01).
    /// </summary>
    internal static CutLabPlanProfile BuildPlanProfile(
        IReadOnlyList<string> requestedStrategySlugs,
        IReadOnlyList<string> requestedThemeSlugs,
        string? requestedArchetype,
        CutLabPlanProfile? priorProfile,
        EdhrecThemeResult planThemeResult)
    {
        IReadOnlyList<string> resolvedStrategies = ValidateStrategySlugs(requestedStrategySlugs);

        bool isFirstPresentation = priorProfile is null;

        IReadOnlyList<CutLabCommanderTheme> checkedThemes;
        if (planThemeResult.IsUnavailable)
        {
            // Why: an outage must not let posted display metadata survive, and must not silently
            // clear a selection the user made while EDHREC was reachable. Preserve slugs, strip metadata.
            HashSet<string> priorSlugs = (priorProfile?.CommanderThemes ?? [])
                .Select(theme => theme.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase);
            checkedThemes = (requestedThemeSlugs.Count > 0 ? requestedThemeSlugs.Where(priorSlugs.Contains) : priorSlugs)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(slug => new CutLabCommanderTheme { Slug = slug })
                .ToArray();
        }
        else if (requestedThemeSlugs.Count == 0 && priorProfile?.CommanderThemesUnavailable == true)
        {
            // Why: the theme fieldset was suppressed on the render that produced this post, so an empty
            // post means nothing was shown to check, not that the user cleared their selection. EDHREC has
            // recovered, so re-validate prior slugs and re-attach the authoritative display metadata.
            Dictionary<string, CutLabCommanderTheme> knownThemesBySlug = planThemeResult.Themes
                .GroupBy(theme => theme.Slug, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Last(), StringComparer.OrdinalIgnoreCase);
            checkedThemes = (priorProfile.CommanderThemes ?? [])
                .Select(theme => theme.Slug)
                .Where(slug => knownThemesBySlug.ContainsKey(slug))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(slug => knownThemesBySlug[slug])
                .ToArray();
        }
        else if (isFirstPresentation && requestedThemeSlugs.Count == 0)
        {
            checkedThemes = EdhrecCommanderThemeService.SelectDefaultThemes(planThemeResult.Themes);
        }
        else
        {
            Dictionary<string, CutLabCommanderTheme> knownThemesBySlug = planThemeResult.Themes
                .GroupBy(theme => theme.Slug, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Last(), StringComparer.OrdinalIgnoreCase);
            checkedThemes = requestedThemeSlugs
                .Where(slug => knownThemesBySlug.ContainsKey(slug))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(slug => knownThemesBySlug[slug])
                .ToArray();
        }

        return new CutLabPlanProfile
        {
            Archetype = CutLabArchetypeCatalog.NormalizeSlug(requestedArchetype),
            GenericStrategies = resolvedStrategies,
            CommanderThemes = checkedThemes,
            CommanderThemesUnavailable = planThemeResult.IsUnavailable,
        };
    }

    internal static IReadOnlyList<string> ValidateStrategySlugs(IEnumerable<string> slugs)
        => slugs.Where(slug => DeckPlanStrategyCatalog.TryGetBySlug(slug, out _))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static IReadOnlyDictionary<string, CutLabCardTextView> BuildCardTextByCardName(
        IReadOnlyList<CutLabPoolCard> pool,
        IReadOnlyList<ScryfallCardData> preResolvedCards)
    {
        IReadOnlyDictionary<string, ScryfallCardData> resolvedByName = CutLabCardNames.ToLastWinsDictionary(
            preResolvedCards,
            card => card.Name);
        Dictionary<string, CutLabCardTextView> cardTextByCardName = new(StringComparer.OrdinalIgnoreCase);

        foreach (CutLabPoolCard card in pool)
        {
            if (resolvedByName.TryGetValue(CutLabCardNames.Normalize(card.Name), out ScryfallCardData? resolvedCard))
            {
                (string? power, string? toughness) = ResolvePowerAndToughness(resolvedCard);
                cardTextByCardName[card.Name] = new CutLabCardTextView
                {
                    TypeLine = resolvedCard.TypeLine,
                    ManaCost = resolvedCard.ManaCost,
                    SetCode = resolvedCard.Set,
                    CollectorNumber = resolvedCard.CollectorNumber,
                    OracleText = ResolveOracleText(resolvedCard),
                    Power = power,
                    Toughness = toughness,
                    Cmc = card.LastKnownCmc,
                    CastPercent = card.LastKnownCastPercent,
                };
            }
        }

        return cardTextByCardName;
    }

    private static string? ResolveOracleText(ScryfallCardData card)
    {
        if (!string.IsNullOrWhiteSpace(card.OracleText))
        {
            return card.OracleText;
        }

        if (card.CardFaces is not { Count: > 0 } faces)
        {
            return card.OracleText;
        }

        string joined = string.Join(
            "\n\n//\n\n",
            faces
                .Where(face => !string.IsNullOrWhiteSpace(face.OracleText))
                .Select(face => string.IsNullOrWhiteSpace(face.Name)
                    ? face.OracleText!.Trim()
                    : $"{face.Name}\n{face.OracleText!.Trim()}"));

        return joined.Length > 0 ? joined : card.OracleText;
    }

    private static (string? Power, string? Toughness) ResolvePowerAndToughness(ScryfallCardData card)
    {
        var power = card.Power;
        var toughness = card.Toughness;
        if (string.IsNullOrWhiteSpace(card.OracleText)
            && (string.IsNullOrWhiteSpace(power) || string.IsNullOrWhiteSpace(toughness))
            && card.CardFaces is { Count: > 0 })
        {
            power = card.CardFaces[0].Power;
            toughness = card.CardFaces[0].Toughness;
        }

        return !string.IsNullOrWhiteSpace(power) && !string.IsNullOrWhiteSpace(toughness)
            ? (power, toughness)
            : (null, null);
    }

    private static IReadOnlyDictionary<string, CutLabComboBadgeView> BuildComboBadgeByCardName(
        IReadOnlyDictionary<string, CutLabCardComboMembership> cardComboMembership)
    {
        Dictionary<string, CutLabComboBadgeView> comboBadgeByCardName = new(CutLabCardNames.Comparer);

        foreach ((string normalizedCardName, CutLabCardComboMembership membership) in cardComboMembership)
        {
            if (CutLabSharedHelpers.DescribeComboBadge(membership) is { } badge)
            {
                comboBadgeByCardName[normalizedCardName] = new CutLabComboBadgeView
                {
                    BadgeState = badge.State,
                    Context = badge.Context,
                };
            }
        }

        return comboBadgeByCardName;
    }

    private async Task<(IReadOnlyList<string> Cards, Exception? Error)> LoadBanListAsync(CancellationToken cancellationToken)
    {
        // Capture failures so an early resolution return cannot leave a faulted task unobserved.
        try
        {
            return (await _banListService.GetBannedCardsAsync(cancellationToken).ConfigureAwait(false), null);
        }
        catch (Exception exception)
        {
            return ([], exception);
        }
    }

    private async Task<IReadOnlyList<string>> ResolveBannedCardsPresentAsync(
        IReadOnlyList<ResolvedCutLabEntry> entries,
        Task<(IReadOnlyList<string> Cards, Exception? Error)> banListTask)
    {
        var (bannedCards, error) = await banListTask.ConfigureAwait(false);
        if (error is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }
        var bannedSet = bannedCards.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var present = entries
            .Select(entry => entry.Name)
            .Where(name => bannedSet.Contains(name))
            .DistinctAndOrderNames()
            .ToArray();

        if (present.Length > 0)
        {
            _logger.LogInformation("Cut Lab intake found {BannedCardCount} banned card(s) in the submitted pool.", present.Length);
        }

        return present;
    }

    private static CutLabProcessResult Error(string message, IReadOnlyList<string>? warnings = null) =>
        new()
        {
            ErrorMessage = message,
            Warnings = warnings ?? [],
        };

    /// <summary>Carries a deck entry's quantity, board role, and resolved Scryfall card through Cut Lab intake.</summary>
    private sealed record ResolvedCutLabEntry(DeckEntry Source, ScryfallCardData? Card)
    {
        public string Name
        {
            get
            {
                if (Card is not { } card)
                {
                    return Source.Name;
                }

                string sourceName = CutLabCardNames.Normalize(Source.Name);
                // Why: pasted face names are accepted inputs and must stay in the pool and export.
                return CutLabCardNames.Comparer.Equals(sourceName, CutLabCardNames.Normalize(card.Name))
                    || OracleIdentity.Aliases(card.Name, card.CardFaces?.Select(face => face.Name).OfType<string>()).Contains(sourceName)
                    ? Source.Name
                    : card.Name;
            }
        }

        public int Quantity => Source.Quantity;
        public string TypeLine => Card?.TypeLine ?? string.Empty;
        public bool IsCommander => string.Equals(Source.Board, "commander", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Returns validated commanders and fallback choices so Cut Lab can request ambiguous selections.</summary>
    private sealed record CommanderResolution(
        IReadOnlyList<string> CommanderNames,
        IReadOnlyList<string> CommanderChoices,
        bool SelectionRequired,
        bool HasEligibleChoices = false);

    /// <summary>Supplies empty simulation results when Cut Lab simulation is not configured.</summary>
    private sealed class NoOpCutLabSimulationService : ICutLabSimulationService
    {
        public static NoOpCutLabSimulationService Instance { get; } = new();

        public Task<CutLabSimulationResult> BuildSnapshotResult(
            IReadOnlyList<CutLabPoolCard> workingList,
            string? playExperience,
            int? trialsOverride = ICutLabSimulationService.InLoopTrials,
            string? poolKey = null,
            CutLabGoalSettings? goals = null,
            IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
            CutLabSimRoles? simRoles = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new CutLabSimulationResult());

        public Task<CutLabMetricSnapshot> BuildSnapshot(
            IReadOnlyList<CutLabPoolCard> workingList,
            string? playExperience,
            int? trialsOverride = ICutLabSimulationService.InLoopTrials,
            string? poolKey = null,
            CutLabGoalSettings? goals = null,
            IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
            CutLabSimRoles? simRoles = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new CutLabMetricSnapshot());

        public Task<CutLabProposalDeltas> ComputeProposalDeltas(
            IReadOnlyList<CutLabPoolCard> currentWorkingList,
            string candidateCardName,
            string? playExperience,
            int? trialsOverride = ICutLabSimulationService.InLoopTrials,
            string? poolKey = null,
            CutLabGoalSettings? goals = null,
            IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
            CutLabSimRoles? simRoles = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new CutLabProposalDeltas
            {
                CardName = candidateCardName,
            });
    }
}
