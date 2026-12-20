using DeckFlow.Core.Analysis;
using DeckFlow.Core.Commander;
using DeckFlow.Core.CutLab;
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

/// <summary>
/// Default Cut Lab page-service orchestrator: the Web adapter that reconciles and loads deck sources,
/// delegates analysis to <see cref="ICutLabAnalysisService"/>, and serializes the page session.
/// </summary>
internal sealed class CutLabPageService : ICutLabPageService
{
    /// <summary>Commander-aware role-floor defaults flag key; owned by <see cref="CutLabAnalysisService"/>.</summary>
    public const string CommanderFloorsFlagKey = CutLabAnalysisService.CommanderFloorsFlagKey;

    /// <summary>Warning shown for a stored session with no bracket scale marker.</summary>
    public const string LegacyBracketScaleNotice = CutLabAnalysisService.LegacyBracketScaleNotice;

    private readonly IDeckEntryLoader _deckEntryLoader;
    private readonly ICutLabAnalysisService _analysisService;

    /// <summary>Creates the Cut Lab page service.</summary>
    /// <param name="deckEntryLoader">Deck loader for URL/paste imports.</param>
    /// <param name="cardResolver">Scryfall resolver for type-line lookup; used only to build the fallback analyzer.</param>
    /// <param name="banListService">Commander banlist service; used only to build the fallback analyzer.</param>
    /// <param name="manabaseBaseline">Optional bracket baseline dependency for the fallback analyzer.</param>
    /// <param name="cedhBaseline">Optional cEDH commander baseline dependency for the fallback analyzer.</param>
    /// <param name="roleFloorBaseline">Optional commander role-floor baseline dependency for the fallback analyzer.</param>
    /// <param name="analysisContextBuilder">Optional shared analysis-context builder for the fallback analyzer.</param>
    /// <param name="simulationService">Optional simulation service for the fallback analyzer.</param>
    /// <param name="logger">Optional logger shared with the fallback analyzer.</param>
    /// <param name="featureFlags">Optional feature-flag cache for the fallback analyzer.</param>
    /// <param name="floorResolver">Optional shared floor resolver for the fallback analyzer.</param>
    /// <param name="planAffinityFactory">Optional plan-affinity factory for the fallback analyzer.</param>
    /// <param name="themeService">Optional EDHREC commander-theme source for the fallback analyzer.</param>
    /// <param name="simMode">Optional request-scoped final-roles flag for the fallback analyzer.</param>
    /// <param name="simRolesProvider">Optional original-pool simulator roles provider for the fallback analyzer.</param>
    /// <param name="analysisService">Typed analyzer; when omitted one is built from the dependencies above.</param>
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
        ICutLabSimRolesProvider? simRolesProvider = null,
        ICutLabAnalysisService? analysisService = null)
    {
        ArgumentNullException.ThrowIfNull(deckEntryLoader);
        ArgumentNullException.ThrowIfNull(cardResolver);
        ArgumentNullException.ThrowIfNull(banListService);

        _deckEntryLoader = deckEntryLoader;
        // Why: direct construction (tests, tools) keeps working without registering the typed analyzer.
        _analysisService = analysisService ?? new CutLabAnalysisService(
            cardResolver,
            banListService,
            manabaseBaseline,
            cedhBaseline,
            roleFloorBaseline,
            analysisContextBuilder,
            simulationService,
            logger,
            featureFlags,
            floorResolver,
            planAffinityFactory,
            themeService,
            simMode,
            simRolesProvider);
    }

    /// <summary>
    /// Test-only probe for the DI guard that verifies the optional structural-analysis services are
    /// actually registered in the production container shape.
    /// </summary>
    internal bool HasStructuralAnalysisDependencies =>
        _analysisService is CutLabAnalysisService { HasStructuralAnalysisDependencies: true };

    /// <summary>Builds a validated plan profile from posted slugs; see <see cref="CutLabAnalysisService"/>.</summary>
    internal static CutLabPlanProfile BuildPlanProfile(
        IReadOnlyList<string> requestedStrategySlugs,
        IReadOnlyList<string> requestedThemeSlugs,
        string? requestedArchetype,
        CutLabPlanProfile? priorProfile,
        EdhrecThemeResult planThemeResult)
        => CutLabAnalysisService.BuildPlanProfile(
            requestedStrategySlugs, requestedThemeSlugs, requestedArchetype, priorProfile, planThemeResult);

    /// <summary>Keeps only strategy slugs that resolve against the strategy catalog.</summary>
    internal static IReadOnlyList<string> ValidateStrategySlugs(IEnumerable<string> slugs)
        => CutLabAnalysisService.ValidateStrategySlugs(slugs);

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

        var options = new CutLabAnalysisOptions
        {
            PrimaryPlan = request.PrimaryPlan,
            SecondaryPlan = request.SecondaryPlan,
            PlanStrategies = request.PlanStrategies ?? [],
            PlanThemes = request.PlanThemes ?? [],
            PlanArchetype = request.PlanArchetype,
            Bracket = request.Bracket,
            PlayExperience = request.PlayExperience,
            IncludeSideboard = request.IncludeSideboard,
            IncludeMaybeboard = request.IncludeMaybeboard,
            IncludedBoardsUnavailable = load.IncludedBoardsUnavailable,
            SelectedCommander = request.SelectedCommander,
            PriorState = CutLabStateSerializer.Deserialize(request.CutLabStateJson, request.Bracket),
        };

        CutLabAnalysisResult analysis = await _analysisService
            .AnalyzeAsync(load.Entries, options, cancellationToken)
            .ConfigureAwait(false);

        // Why: loader warnings precede analysis warnings, matching the order of the pre-seam page flow.
        string[] allWarnings = [.. warnings, .. analysis.Facts.Warnings];
        if (!analysis.Facts.HasResult)
        {
            return Error(analysis.Facts.ErrorMessage ?? string.Empty, allWarnings);
        }

        string serializedStateJson;
        try
        {
            serializedStateJson = CutLabStateSerializer.Serialize(analysis.Facts.State!);
        }
        catch (InvalidOperationException exception)
        {
            return Error(exception.Message, allWarnings);
        }

        return ToProcessResult(analysis, allWarnings, serializedStateJson, load.DeckName);
    }

    private static CutLabProcessResult ToProcessResult(
        CutLabAnalysisResult analysis,
        IReadOnlyList<string> warnings,
        string serializedStateJson,
        string? deckName)
    {
        CutLabAnalysisFacts facts = analysis.Facts;

        // Why: card text reads the final pool after simulation stamped card values, and the badge view reads the same resolved snapshot.
        return new()
        {
            State = facts.State,
            SerializedStateJson = serializedStateJson,
            CardCount = facts.CardCount,
            BoardCounts = facts.BoardCounts,
            BannedCardsPresent = facts.BannedCardsPresent,
            IsLegal = facts.IsLegal,
            CommanderSelectionRequired = facts.CommanderSelectionRequired,
            CommanderChoices = facts.CommanderChoices,
            Warnings = warnings,
            ComboDataAvailable = facts.ComboDataAvailable,
            CategoryDataAvailable = facts.CategoryDataAvailable,
            RoleAssignmentsByCardName = facts.RoleAssignmentsByCardName,
            TagSourcedRolesByCardName = facts.TagSourcedRolesByCardName,
            ActiveTriggerFamilies = facts.ActiveTriggerFamilies,
            CardTextByCardName = CutLabPagePresentation.BuildCardTextByCardName(facts.State!.Pool, analysis.ResolvedCards),
            ComboBadgeByCardName = CutLabPagePresentation.BuildComboBadgeByCardName(analysis.CardComboMembership),
            ResolvedFloors = facts.ResolvedFloors,
            Findings = facts.Findings,
            RoundPlan = analysis.RoundPlan,
            InitialProposalDeltas = facts.InitialProposalDeltas,
            CurrentSnapshot = facts.CurrentSnapshot,
            TransientBaseline = analysis.TransientBaseline,
            CurrentActualLands = facts.CurrentActualLands,
            CurrentTargetLands = facts.CurrentTargetLands,
            CommanderFloorsEnabled = facts.CommanderFloorsEnabled,
            HasResult = true,
            DeckName = deckName,
            AvailableCommanderThemes = facts.AvailableCommanderThemes,
            CommanderThemesUnavailable = facts.CommanderThemesUnavailable,
            ArchetypeSuggestion = analysis.ArchetypeSuggestion,
        };
    }

    private static CutLabProcessResult Error(string message, IReadOnlyList<string>? warnings = null) =>
        new()
        {
            ErrorMessage = message,
            Warnings = warnings ?? [],
        };
}
