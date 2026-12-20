using DeckFlow.Core.Bracket;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Models;

namespace DeckFlow.Web.Services.Bracket;

/// <summary>
/// Adapts the Commander Spellbook lookup to the Core <see cref="IBracketComboEvidenceProvider"/> port.
/// </summary>
internal sealed class BracketSpellbookComboEvidenceProvider : IBracketComboEvidenceProvider
{
    private readonly ICommanderSpellbookService _spellbookService;

    /// <summary>Creates the adapter over the Spellbook service.</summary>
    /// <param name="spellbookService">Looks up combos for a deck.</param>
    public BracketSpellbookComboEvidenceProvider(ICommanderSpellbookService spellbookService)
    {
        ArgumentNullException.ThrowIfNull(spellbookService);
        _spellbookService = spellbookService;
    }

    /// <inheritdoc />
    public async Task<CommanderComboEvidence> GetEvidenceAsync(
        IReadOnlyList<DeckEntry> entries,
        CancellationToken cancellationToken = default)
    {
        // Null means unavailable. Select uses the full set of complete Spellbook pairs.
        CommanderSpellbookResult? comboResult = await _spellbookService
            .FindCombosAsync(entries, cancellationToken)
            .ConfigureAwait(false);

        return CommanderComboEvidence.FromCombos(SpellbookTwoCardCombos.Select(comboResult));
    }
}
