using DeckFlow.Core.Goldfish.Swaps;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>Summarizes interaction for a prepared swap variant.</summary>
public interface ISwapInteractionService
{
    /// <summary>Counts interaction for the variant's entries and resolves the floors for the chosen bracket.</summary>
    InteractionSummary Summarize(IReadOnlyList<DeckCardEntry> entries, int bracket,
        IReadOnlyDictionary<string, (InteractionJob Jobs, InteractionTarget Hits)>? ownerCorrections = null);
}
