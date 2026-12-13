using DeckFlow.Core.Loading;
using DeckFlow.Core.Models;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentObservationDeckLoader(IReadOnlyDictionary<string, DeckEntry[]> decks) : IDeckEntryLoader
{
    public Task<List<DeckEntry>> LoadAsync(DeckLoadRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(Read(request.InputValue, cancellationToken));

    public Task<DeckSourceLoadResult> LoadFromSourceAsync(string deckSource,
        UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new DeckSourceLoadResult(Read(deckSource, cancellationToken), FallbackNotice: null));

    public void ValidateCommanderDeckSize(string systemName, IReadOnlyList<DeckEntry> entries, int requiredDeckSize = 100)
    {
        // Stored revisions can include working pools and drafts of any size.
    }

    private List<DeckEntry> Read(string revisionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return decks.TryGetValue(revisionId, out var entries)
            ? entries.ToList()
            : throw new InvalidOperationException("Unknown stored deck observation input.");
    }
}
