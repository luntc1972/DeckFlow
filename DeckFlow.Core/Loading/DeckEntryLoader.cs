using DeckFlow.Core.Filtering;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Models;
using DeckFlow.Core.Parsing;

namespace DeckFlow.Core.Loading;

/// <summary>
/// Loads deck entries from the supported platforms and validates Commander deck size.
/// </summary>
public interface IDeckCommanderLoader
{
    /// <summary>Loads a deck from a URL or pasted export text.</summary>
    Task<DeckSourceLoadResult> LoadFromSourceAsync(
        string deckSource,
        UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized,
        CancellationToken cancellationToken = default);
}

/// <summary>Loads and validates deck entries.</summary>
public interface IDeckEntryLoader
{
    /// <summary>
    /// Loads a deck using the supplied request.
    /// </summary>
    /// <param name="request">Deck loading request to execute.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The parsed or imported deck entries.</returns>
    Task<List<DeckEntry>> LoadAsync(DeckLoadRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads a deck from a URL or pasted export text by auto-detecting the source platform.
    /// </summary>
    /// <param name="deckSource">Deck URL or pasted export text.</param>
    /// <param name="unrecognizedBehavior">How to surface an unrecognized pasted deck after both parsers are attempted.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The loaded deck entries and optional import notice.</returns>
    Task<DeckSourceLoadResult> LoadFromSourceAsync(
        string deckSource,
        UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Ensures a Commander deck contains the expected playable card count.
    /// </summary>
    /// <param name="systemName">Display name used in validation messages.</param>
    /// <param name="entries">Deck entries to validate.</param>
    /// <param name="requiredDeckSize">Expected Commander deck size.</param>
    void ValidateCommanderDeckSize(string systemName, IReadOnlyList<DeckEntry> entries, int requiredDeckSize = 100);
}

/// <summary>
/// Carries source-loaded deck entries alongside any optional import notice.
/// </summary>
public sealed record DeckSourceLoadResult(List<DeckEntry> Entries, string? FallbackNotice, string? DetectedCompanionName = null, bool IncludedBoardsUnavailable = false)
{
    /// <summary>Imported deck name, when available.</summary>
    public string? DeckName { get; init; }
}

/// <summary>
/// Controls how the loader surfaces unrecognized pasted deck text after trying both parsers.
/// </summary>
public enum UnrecognizedPasteBehavior
{
    /// <summary>
    /// Swallow both parse failures and throw the generic not-recognized error.
    /// </summary>
    ThrowNotRecognized,

    /// <summary>
    /// Let the second parser's <see cref="DeckParseException"/> propagate.
    /// </summary>
    PropagateParseException
}

/// <summary>
/// Default implementation of <see cref="IDeckEntryLoader"/>.
/// </summary>
public sealed class DeckEntryLoader : IDeckEntryLoader, IDeckCommanderLoader
{
    private readonly IMoxfieldDeckImporter _moxfieldDeckImporter;
    private readonly IArchidektDeckImporter _archidektDeckImporter;
    private readonly MoxfieldParser _moxfieldParser;
    private readonly ArchidektParser _archidektParser;

    /// <summary>
    /// Creates a new loader with the importers and parsers needed for deck loading.
    /// </summary>
    /// <param name="moxfieldDeckImporter">Moxfield importer.</param>
    /// <param name="archidektDeckImporter">Archidekt importer.</param>
    /// <param name="moxfieldParser">Moxfield text parser.</param>
    /// <param name="archidektParser">Archidekt text parser.</param>
    public DeckEntryLoader(
        IMoxfieldDeckImporter moxfieldDeckImporter,
        IArchidektDeckImporter archidektDeckImporter,
        MoxfieldParser moxfieldParser,
        ArchidektParser archidektParser)
    {
        _moxfieldDeckImporter = moxfieldDeckImporter;
        _archidektDeckImporter = archidektDeckImporter;
        _moxfieldParser = moxfieldParser;
        _archidektParser = archidektParser;
    }

    /// <inheritdoc />
    public async Task<List<DeckEntry>> LoadAsync(DeckLoadRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var entries = request.Platform switch
        {
            DeckPlatform.Moxfield => await LoadMoxfieldAsync(request, cancellationToken).ConfigureAwait(false),
            DeckPlatform.Archidekt => await LoadArchidektAsync(request, cancellationToken).ConfigureAwait(false),
            _ => throw new InvalidOperationException($"Unsupported deck platform: {request.Platform}."),
        };

        if (request.ExcludeMaybeboard && request.Platform == DeckPlatform.Moxfield)
        {
            return DeckEntryFilter.ExcludeMaybeboard(entries);
        }

        return entries;
    }

    /// <inheritdoc />
    public async Task<DeckSourceLoadResult> LoadFromSourceAsync(
        string deckSource,
        UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized,
        CancellationToken cancellationToken = default)
    {
        var normalizedDeckSource = deckSource.Trim();
        if (Uri.TryCreate(normalizedDeckSource, UriKind.Absolute, out var uri))
        {
            if (DeckSourceHost.IsMoxfield(uri))
            {
                var result = await _moxfieldDeckImporter.ImportWithSourceAsync(deckSource, cancellationToken).ConfigureAwait(false);
                return new DeckSourceLoadResult(result.Entries.ToList(), result.FallbackNotice, result.DetectedCompanionName, result.Source == MoxfieldImportSource.CommanderSpellbookFallback) { DeckName = result.DeckName };
            }

            if (DeckSourceHost.IsArchidekt(uri))
            {
                var result = await _archidektDeckImporter.ImportWithNameAsync(deckSource, cancellationToken).ConfigureAwait(false);
                return new DeckSourceLoadResult(result.Entries, null) { DeckName = result.DeckName };
            }
        }

        try
        {
            if (TryParseMoxfieldPaste(deckSource) is { } moxfieldResult)
            {
                return moxfieldResult;
            }

            return new DeckSourceLoadResult(_archidektParser.ParseText(deckSource), null);
        }
        catch (DeckParseException exception) when (unrecognizedBehavior == UnrecognizedPasteBehavior.ThrowNotRecognized)
        {
            if (exception.IsQuantityOutOfRange)
            {
                throw new InvalidOperationException(exception.Message, exception);
            }
        }

        throw new InvalidOperationException("The submitted deck was not recognized as a Moxfield URL, Archidekt URL, or a Moxfield, Archidekt, or MTG Arena deck export.");
    }

    private DeckSourceLoadResult? TryParseMoxfieldPaste(string deckSource)
    {
        try
        {
            var entries = _moxfieldParser.ParseText(deckSource);
            // Why: a category suffix should affect only its own card, preserving Moxfield's section handling.
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                // Why: only a name still holding "[" can carry a category suffix; skip the re-parse otherwise.
                if (entry.Name.Contains('[')
                    && ArchidektParser.TryParseCategorizedCardLine($"{entry.Quantity} {entry.Name}", entry.Board, out var categorized))
                {
                    entries[i] = categorized with { Quantity = entry.Quantity, IsFoil = categorized.IsFoil || entry.IsFoil };
                }
            }

            return new DeckSourceLoadResult(entries, null);
        }
        // Why: Format detection can retry another parser, but a matched quantity error must surface.
        catch (DeckParseException exception) when (!exception.IsQuantityOutOfRange)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public void ValidateCommanderDeckSize(string systemName, IReadOnlyList<DeckEntry> entries, int requiredDeckSize = 100)
    {
        var count = CountCommanderDeckCards(entries);

        if (count != requiredDeckSize)
        {
            throw new InvalidOperationException($"{systemName} deck must contain exactly {requiredDeckSize} cards across commander and mainboard. Found {count}.");
        }
    }

    internal static int CountCommanderDeckCards(IEnumerable<DeckEntry> entries)
        => entries
            .Where(entry =>
                !string.Equals(entry.Board, "maybeboard", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(entry.Board, "sideboard", StringComparison.OrdinalIgnoreCase))
            .Sum(entry => entry.Quantity);

    /// <summary>
    /// Loads a Moxfield deck using the request settings.
    /// </summary>
    /// <param name="request">Deck loading request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The loaded deck entries.</returns>
    private async Task<List<DeckEntry>> LoadMoxfieldAsync(DeckLoadRequest request, CancellationToken cancellationToken)
    {
        return request.InputKind switch
        {
            DeckInputKind.PublicUrl => await _moxfieldDeckImporter.ImportAsync(request.InputValue, cancellationToken).ConfigureAwait(false),
            DeckInputKind.PastedText => _moxfieldParser.ParseText(request.InputValue),
            DeckInputKind.FilePath => _moxfieldParser.ParseFile(request.InputValue),
            _ => throw new InvalidOperationException($"Unsupported deck input kind: {request.InputKind}."),
        };
    }

    /// <summary>
    /// Loads an Archidekt deck using the request settings.
    /// </summary>
    /// <param name="request">Deck loading request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The loaded deck entries.</returns>
    private async Task<List<DeckEntry>> LoadArchidektAsync(DeckLoadRequest request, CancellationToken cancellationToken)
    {
        return request.InputKind switch
        {
            DeckInputKind.PublicUrl => await _archidektDeckImporter.ImportAsync(request.InputValue, cancellationToken).ConfigureAwait(false),
            DeckInputKind.PastedText => _archidektParser.ParseText(request.InputValue),
            DeckInputKind.FilePath => _archidektParser.ParseFile(request.InputValue),
            _ => throw new InvalidOperationException($"Unsupported deck input kind: {request.InputKind}."),
        };
    }
}
