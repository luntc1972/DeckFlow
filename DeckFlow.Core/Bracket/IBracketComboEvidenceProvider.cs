using DeckFlow.Core.Commander;
using DeckFlow.Core.Models;

namespace DeckFlow.Core.Bracket;

/// <summary>
/// Supplies the two-card combo evidence the bracket classifier evaluates for a loaded deck.
/// </summary>
public interface IBracketComboEvidenceProvider
{
    /// <summary>
    /// Looks up combo evidence for the deck's entries. Unavailable lookups surface as unavailable evidence,
    /// never as an empty combo list.
    /// </summary>
    /// <param name="entries">The loaded deck entries, in their original order.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The combo evidence: available pairs, none found, or unavailable.</returns>
    Task<CommanderComboEvidence> GetEvidenceAsync(
        IReadOnlyList<DeckEntry> entries,
        CancellationToken cancellationToken = default);
}
