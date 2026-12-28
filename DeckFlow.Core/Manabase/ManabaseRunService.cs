using DeckFlow.Core.Loading;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Core.Manabase;

/// <summary>Shares mana-base request policy between Web and tool callers.</summary>
public sealed class ManabaseRunService : IManabaseRunService
{
    private readonly IManabaseAnalysisService _manabaseAnalysisService;
    private readonly IManabaseAnalysisFeatures _featureFlags;
    private readonly IManabaseBracketClassifier _bracketClassification;
    private readonly ILogger _logger;

    /// <summary>Creates the request runner with analysis, feature decisions, and bracket classification.</summary>
    public ManabaseRunService(
        IManabaseAnalysisService manabaseAnalysisService,
        IManabaseAnalysisFeatures featureFlags,
        IManabaseBracketClassifier bracketClassification,
        ILogger logger)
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
        IManabaseRunRequest request,
        ManabaseStageTracker? stageTracker,
        CancellationToken cancellationToken = default)
        => RunCoreAsync(
            request,
            (options, tracker, token) => _manabaseAnalysisService.AnalyzeAsync(
                request.DeckSource, request.DeckName, options, tracker, token),
            token => _bracketClassification.ClassifyFloorAsync(request.DeckSource, request.DeckName, token),
            stageTracker,
            cancellationToken);

    /// <inheritdoc />
    public Task<ManabaseRunResult> RunLoadedDeckAsync(
        IManabaseRunRequest request,
        DeckSourceLoadResult loadedDeck,
        ManabaseStageTracker? stageTracker,
        CancellationToken cancellationToken = default)
        => RunCoreAsync(
            request,
            (options, tracker, token) => _manabaseAnalysisService.AnalyzeLoadedDeckAsync(
                loadedDeck, request.DeckName, options, tracker, token),
            token => _bracketClassification.ClassifyLoadedDeckFloorAsync(loadedDeck, request.DeckName, token),
            stageTracker,
            cancellationToken);

    // Why: both entry points share flags, knob normalization, bracket choice and result wrapping;
    // only the analysis call and the matching floor classification (source vs loaded deck) differ.
    private async Task<ManabaseRunResult> RunCoreAsync(
        IManabaseRunRequest request,
        Func<ManabaseAnalysisOptions, ManabaseStageTracker, CancellationToken, Task<ManabaseAnalysisResult>> analyzeAsync,
        Func<CancellationToken, Task<int>> classifyFloorAsync,
        ManabaseStageTracker? stageTracker,
        CancellationToken cancellationToken)
    {
        bool focusedTierEnabled = IsFocusedTierEnabled();
        bool baselineEnabled = IsBaselineFlagEnabled();
        NormalizeKnobs(request, focusedTierEnabled);
        var parsed = ManabaseCostOverrideParser.ParseWithDiagnostics(request.CostOverridesText);
        (int? bracket, ManabaseBracketSource? bracketSource) =
            await ResolveEffectiveBracketAsync(request, baselineEnabled, classifyFloorAsync, cancellationToken);
        var options = new ManabaseAnalysisOptions
        {
            Mode = request.Mode,
            CommanderImportance = request.CommanderImportance,
            CompanionDesignator = request.CompanionName,
            SelectedCommander = request.SelectedCommander,
            CommanderByTurn = request.CommanderByTurn,
            HoldAnswerName = request.HoldAnswerName,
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
    public void NormalizeKnobs(IManabaseRunRequest request, bool focusedTierEnabled)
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
        IManabaseRunRequest request,
        bool baselineEnabled,
        Func<CancellationToken, Task<int>> classifyFloorAsync,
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

        return await AutoClassifyBracketCoreAsync(classifyFloorAsync, _logger, cancellationToken);
    }

    /// <summary>
    /// Classifies the deck's bracket for automatic selection. Shared with <c>ManabaseCommandRunner</c> so the
    /// CLI applies the same floor clamp and fail-open policy as the runner.
    /// </summary>
    /// <param name="classifier">Returns the classified bracket floor.</param>
    /// <param name="deckSource">The exact deck source to classify.</param>
    /// <param name="deckName">Optional deck name.</param>
    /// <param name="logger">Receives the fail-open warning.</param>
    /// <param name="cancellationToken">Cancellation token; cancellation propagates rather than failing open.</param>
    /// <returns>The clamped bracket (at least 2) tagged as automatic, or <c>(null, null)</c> when classification fails.</returns>
    public static Task<(int? Bracket, ManabaseBracketSource? Source)> AutoClassifyBracketAsync(
        IManabaseBracketClassifier classifier,
        string deckSource,
        string? deckName,
        ILogger logger,
        CancellationToken cancellationToken)
        => AutoClassifyBracketCoreAsync(
            token => classifier.ClassifyFloorAsync(deckSource, deckName, token), logger, cancellationToken);

    // Why: the source and loaded-deck routes share the floor clamp, Auto marker and fail-open policy;
    // only the floor lookup differs.
    private static async Task<(int? Bracket, ManabaseBracketSource? Source)> AutoClassifyBracketCoreAsync(
        Func<CancellationToken, Task<int>> classifyFloorAsync,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        try
        {
            int floor = await classifyFloorAsync(cancellationToken);
            int bracket = Math.Max(2, floor);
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
        => _featureFlags.IsEnabled(ManabaseAnalysisFeature.Baseline);

    /// <inheritdoc />
    public bool IsFocusedTierEnabled()
        => _featureFlags.IsEnabled(ManabaseAnalysisFeature.FocusedTier);
}
