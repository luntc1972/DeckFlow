using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Models;
using DeckFlow.Web.Services;
using Microsoft.Extensions.Logging;

namespace DeckFlow.CLI.CategoryKnowledgeApi;

/// <summary>
/// Write side for CLI runs that read prod knowledge remotely: the API is read-only, so observations are dropped.
/// </summary>
public sealed class NoOpCategoryObservationWriter : ICategoryObservationWriter
{
    private readonly ILogger<NoOpCategoryObservationWriter> _logger;

    /// <summary>
    /// Creates the writer.
    /// </summary>
    /// <param name="logger">Debug logger for dropped writes.</param>
    public NoOpCategoryObservationWriter(ILogger<NoOpCategoryObservationWriter> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public Task<UrlImportPersistResult> PersistUrlImportDeckAsync(string url, IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("Remote knowledge: dropped URL import of {EntryCount} entries", entries.Count);
        return Task.FromResult(new UrlImportPersistResult(Archived: false));
    }

    /// <inheritdoc />
    public Task PersistObservedCategoriesAsync(string source, string cardName, IReadOnlyList<string> categories, int quantity = 1, string board = "mainboard", int deckCountIncrement = 0, CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("Remote knowledge: dropped {CategoryCount} observed categories from {Source}", categories.Count, source);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    [Obsolete("Use the ArchidektDeckMetadata overload; this one silently discards captured metadata.")]
    public Task MarkUrlDeckProcessedAsync(string deckId, string? commanderName, CancellationToken cancellationToken = default)
        => MarkUrlDeckProcessedAsync(deckId, commanderName, metadata: null, cancellationToken);

    /// <inheritdoc />
    public Task MarkUrlDeckProcessedAsync(string deckId, string? commanderName, ArchidektDeckMetadata? metadata, CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("Remote knowledge: dropped processed-deck mark");
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RejectUrlDeckAsync(string urlSource, string deckId, string? commanderName, ArchidektDeckMetadata? metadata, string skipReason, CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("Remote knowledge: dropped deck rejection from {Source}", urlSource);
        return Task.CompletedTask;
    }
}
