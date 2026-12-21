using DeckFlow.Core.Loading;
using DeckFlow.Core.Parsing;

namespace DeckFlow.Core.CutLab;

/// <summary>
/// Default shared Cut Lab run workflow: the single source-intake, analysis, and serialization path
/// used by both the Web page service and the CLI tool.
/// </summary>
public sealed class CutLabRunService : ICutLabRunService
{
    // Why: mirrors the abuse cap the Web pool validator applies; the message is user-facing and pinned by tests.
    private const int MaxDeckSourceChars = 100_000;

    private readonly IDeckEntryLoader _deckEntryLoader;
    private readonly ICutLabAnalysisService _analysisService;
    private readonly Func<HttpRequestException, string> _formatUpstreamError;

    /// <summary>Creates the shared Cut Lab run service.</summary>
    /// <param name="deckEntryLoader">Deck loader for URL/paste imports.</param>
    /// <param name="analysisService">Typed Cut Lab analyzer.</param>
    /// <param name="formatUpstreamError">Host-provided formatter for upstream HTTP failures.</param>
    public CutLabRunService(
        IDeckEntryLoader deckEntryLoader,
        ICutLabAnalysisService analysisService,
        Func<HttpRequestException, string> formatUpstreamError)
    {
        ArgumentNullException.ThrowIfNull(deckEntryLoader);
        ArgumentNullException.ThrowIfNull(analysisService);
        ArgumentNullException.ThrowIfNull(formatUpstreamError);

        _deckEntryLoader = deckEntryLoader;
        _analysisService = analysisService;
        _formatUpstreamError = formatUpstreamError;
    }

    /// <inheritdoc />
    public async Task<CutLabRunResult> RunAsync(
        string? deckSource,
        CutLabAnalysisOptions options,
        string? priorStateJson = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        var warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(deckSource))
        {
            return new CutLabRunResult();
        }

        if (deckSource.Length > MaxDeckSourceChars)
        {
            return Error("That deck input is too large to import.", warnings);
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
            return Error(_formatUpstreamError(exception), warnings);
        }

        if (!string.IsNullOrWhiteSpace(load.FallbackNotice))
        {
            warnings.Add(load.FallbackNotice);
        }

        if (load.IncludedBoardsUnavailable)
        {
            string boards = options.IncludeSideboard == options.IncludeMaybeboard
                ? "sideboard and considering"
                : options.IncludeSideboard ? "sideboard" : "considering";
            warnings.Add($"Moxfield blocked this request, so {boards} cards were not loaded. Paste the Moxfield export text or use the DeckFlow Bridge extension to include them.");
        }

        var analysisOptions = options with
        {
            IncludedBoardsUnavailable = load.IncludedBoardsUnavailable,
            PriorState = options.PriorState ?? CutLabStateSerializer.Deserialize(priorStateJson, options.Bracket),
        };

        CutLabAnalysisResult analysis = await _analysisService
            .AnalyzeAsync(load.Entries, analysisOptions, cancellationToken)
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

        return new CutLabRunResult
        {
            Analysis = analysis,
            SerializedStateJson = serializedStateJson,
            DeckName = load.DeckName,
            Warnings = allWarnings,
        };
    }

    private static CutLabRunResult Error(string message, IReadOnlyList<string> warnings) =>
        new()
        {
            ErrorMessage = message,
            Warnings = warnings,
        };
}
