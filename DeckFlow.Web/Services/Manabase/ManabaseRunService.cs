using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services.Bracket;
using DeckFlow.Web.Services.FeatureFlags;

namespace DeckFlow.Web.Services.Manabase;

/// <summary>Shares mana-base request policy between Web and tool callers.</summary>
public sealed class ManabaseRunService : IManabaseRunService
{
    private readonly IManabaseAnalysisService _manabaseAnalysisService;
    private readonly IFeatureFlagCache _featureFlags;
    private readonly IBracketClassificationService _bracketClassification;
    private readonly ILogger<ManabaseRunService> _logger;

    /// <summary>Creates the request runner with analysis, feature flags, and bracket classification.</summary>
    public ManabaseRunService(
        IManabaseAnalysisService manabaseAnalysisService,
        IFeatureFlagCache featureFlags,
        IBracketClassificationService bracketClassification,
        ILogger<ManabaseRunService> logger)
    {
        ArgumentNullException.ThrowIfNull(manabaseAnalysisService);
        ArgumentNullException.ThrowIfNull(featureFlags);
        ArgumentNullException.ThrowIfNull(bracketClassification);
        ArgumentNullException.ThrowIfNull(logger);
        _manabaseAnalysisService = manabaseAnalysisService;
        _featureFlags = featureFlags;
        _bracketClassification = bracketClassification;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task<ManabaseRunResult> RunAsync(
        ManabaseRequest request,
        ManabaseStageTracker? stageTracker,
        CancellationToken cancellationToken = default)
        => RunCoreAsync(
            request,
            (options, tracker, token) => _manabaseAnalysisService.AnalyzeAsync(
                request.DeckSource, request.DeckName, options, tracker, token),
            stageTracker,
            cancellationToken);

    /// <inheritdoc />
    public Task<ManabaseRunResult> RunLoadedDeckAsync(
        ManabaseRequest request,
        DeckSourceLoadResult loadedDeck,
        ManabaseStageTracker? stageTracker,
        CancellationToken cancellationToken = default)
        => RunCoreAsync(
            request,
            (options, tracker, token) => _manabaseAnalysisService.AnalyzeLoadedDeckAsync(
                loadedDeck, request.DeckName, options, tracker, token),
            stageTracker,
            cancellationToken);

    // Why: both entry points share flags, knob normalization, bracket choice and result wrapping;
    // only the analysis call differs. The request's DeckSource still feeds the bracket classifier.
    private async Task<ManabaseRunResult> RunCoreAsync(
        ManabaseRequest request,
        Func<ManabaseAnalysisOptions, ManabaseStageTracker, CancellationToken, Task<ManabaseAnalysisResult>> analyzeAsync,
        ManabaseStageTracker? stageTracker,
        CancellationToken cancellationToken)
    {
        bool focusedTierEnabled = IsFocusedTierEnabled();
        bool baselineEnabled = IsBaselineFlagEnabled();
        NormalizeKnobs(request, focusedTierEnabled);
        var parsed = ManabaseCostOverrideParser.ParseWithDiagnostics(request.CostOverridesText);
        (int? bracket, ManabaseBracketSource? bracketSource) =
            await ResolveEffectiveBracketAsync(request, baselineEnabled, cancellationToken);
        var options = new ManabaseAnalysisOptions
        {
            Mode = request.Mode,
            CommanderImportance = request.CommanderImportance,
            CompanionDesignator = request.CompanionName,
            SelectedCommander = request.SelectedCommander,
            CostOverrides = parsed.Overrides,
            Bracket = bracket,
            BracketSource = bracketSource,
        };
        var analysis = await analyzeAsync(options, stageTracker ?? new(), cancellationToken);
        return new ManabaseRunResult(analysis,
            parsed.MalformedLines.Concat(analysis.UnmatchedOverrideNames).ToList(),
            bracket, bracketSource, focusedTierEnabled, baselineEnabled, request.Mode);
    }

    // MEDIUM-1: a hand-crafted post can carry an out-of-range enum value (model binding does not
    // reject unknown ints). Coerce both knobs back to their defaults and write the normalized values
    // onto the request so every action runs a valid mode AND the view re-renders the correct radios
    // (an invalid Mode would otherwise drop the castability table and un-check both radios).
    /// <inheritdoc />
    public void NormalizeKnobs(ManabaseRequest request, bool focusedTierEnabled)
    {
        request.Mode = Enum.IsDefined(typeof(ManabaseMode), request.Mode) ? request.Mode : ManabaseMode.Casual;
        if (request.Mode == ManabaseMode.Focused && !focusedTierEnabled)
        {
            request.Mode = ManabaseMode.Casual;
        }

        request.CommanderImportance = Enum.IsDefined(typeof(CommanderImportance), request.CommanderImportance)
            ? request.CommanderImportance
            : CommanderImportance.Standard;
        request.Bracket = request.Bracket is int bracket && IsValidBracket(bracket) ? request.Bracket : null;
    }

    /// <inheritdoc />
    public bool IsValidBracket(int bracket) => bracket is >= 2 and <= 5;

    private async Task<(int? Bracket, ManabaseBracketSource? Source)> ResolveEffectiveBracketAsync(
        ManabaseRequest request,
        bool baselineEnabled,
        CancellationToken cancellationToken)
    {
        if (request.Bracket is int chosen)
        {
            return (chosen, ManabaseBracketSource.Override);
        }

        if (!baselineEnabled)
        {
            return (null, null);
        }

        return await AutoClassifyBracketAsync(_bracketClassification, request.DeckSource, request.DeckName, _logger, cancellationToken);
    }

    internal static async Task<(int? Bracket, ManabaseBracketSource? Source)> AutoClassifyBracketAsync(
        IBracketClassificationService classifier,
        string deckSource,
        string? deckName,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        try
        {
            BracketClassificationResult classification = await classifier.ClassifyAsync(
                deckSource,
                targetBracketNumber: null,
                platform: "manabase",
                deckName: deckName,
                declaredExtraTurnPlan: false,
                cancellationToken);
            int bracket = Math.Max(2, classification.Assessment.Floor);
            return (bracket, ManabaseBracketSource.Auto);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Manabase bracket auto-classification failed; using mode-derived bracket.");
            return (null, null);
        }
    }

    /// <inheritdoc />
    public bool IsBaselineFlagEnabled()
        => _featureFlags.Snapshot().TryGetValue(ManabaseAnalysisFlagKeys.BaselineFlagKey, out bool enabled)
            && enabled;

    /// <inheritdoc />
    public bool IsFocusedTierEnabled()
        => _featureFlags.Snapshot().TryGetValue(ManabaseAnalysisFlagKeys.FocusedTierFlagKey, out bool enabled)
            && enabled;
}
