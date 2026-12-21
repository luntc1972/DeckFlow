using DeckFlow.Core.Models;

namespace DeckFlow.Core.Diffing;

/// <summary>
/// Carries the loaded deck entries alongside the generated diff.
/// </summary>
public sealed record DeckSyncResult(DeckDiff Diff, LoadedDecks LoadedDecks);
