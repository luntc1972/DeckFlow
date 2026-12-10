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
    public async Task<ManabaseRunResult> RunAsync(
        ManabaseRequest request,
        ManabaseStageTracker? stageTracker,
        CancellationToken cancellationToken = default)
    {
        bool focusedTierEnabled = IsFocusedTierEnabled(_featureFlags);
        bool baselineEnabled = IsBaselineFlagEnabled(_featureFlags);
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
        var analysis = await _manabaseAnalysisService.AnalyzeAsync(
            request.DeckSource, request.DeckName, options, stageTracker ?? new(), cancellationToken);
        return new ManabaseRunResult(analysis,
            parsed.MalformedLines.Concat(analysis.UnmatchedOverrideNames).ToList(),
            bracket, bracketSource, focusedTierEnabled, baselineEnabled);
    }

    // MEDIUM-1: a hand-crafted post can carry an out-of-range enum value (model binding does not
    // reject unknown ints). Coerce both knobs back to their defaults and write the normalized values
    // onto the request so every action runs a valid mode AND the view re-renders the correct radios
    // (an invalid Mode would otherwise drop the castability table and un-check both radios).
    internal static void NormalizeKnobs(ManabaseRequest request, bool focusedTierEnabled)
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

    internal static bool IsValidBracket(int bracket) => bracket is >= 2 and <= 5;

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

        try
        {
            BracketClassificationResult classification = await _bracketClassification.ClassifyAsync(
                request.DeckSource,
                targetBracketNumber: null,
                platform: "manabase",
                deckName: request.DeckName,
                cancellationToken);
            int bracket = Math.Max(2, classification.Classification.BracketNumber);
            return (bracket, ManabaseBracketSource.Auto);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Manabase bracket auto-classification failed; using mode-derived bracket.");
            return (null, null);
        }
    }

    internal static bool IsBaselineFlagEnabled(IFeatureFlagCache featureFlags)
        => featureFlags.Snapshot().TryGetValue(ManabaseAnalysisService.BaselineFlagKey, out bool enabled)
            && enabled;

    internal static bool IsFocusedTierEnabled(IFeatureFlagCache featureFlags)
        => featureFlags.Snapshot().TryGetValue(ManabaseAnalysisService.FocusedTierFlagKey, out bool enabled)
            && enabled;
}
