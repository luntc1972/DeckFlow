using DeckFlow.Core.Integration;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;

namespace DeckFlow.Web.Services.Manabase;

/// <summary>
/// Web adapter for <see cref="IManabaseRoleEvidenceProvider"/>: wraps the optional Commander Spellbook
/// service and category knowledge reader and projects only what plan-role tagging needs.
/// </summary>
internal sealed class ManabaseRoleEvidenceProvider : IManabaseRoleEvidenceProvider
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> EmptyCategories =
        new Dictionary<string, IReadOnlyList<string>>();

    private readonly ICategoryKnowledgeReader? _categoryKnowledge;
    private readonly ICommanderSpellbookService? _spellbook;

    /// <summary>Creates the adapter. A null provider behaves as that source being absent.</summary>
    public ManabaseRoleEvidenceProvider(
        ICategoryKnowledgeReader? categoryKnowledge,
        ICommanderSpellbookService? spellbook)
    {
        _categoryKnowledge = categoryKnowledge;
        _spellbook = spellbook;
    }

    /// <inheritdoc />
    public bool HasComboProvider => _spellbook is not null;

    /// <inheritdoc />
    public async Task<IReadOnlyList<IReadOnlyList<string>>> GetIncludedComboCardNamesAsync(
        IReadOnlyList<DeckEntry> deckCards,
        CancellationToken cancellationToken = default)
    {
        if (_spellbook is null)
        {
            return [];
        }

        CommanderSpellbookResult? combos = await _spellbook.FindCombosAsync(deckCards, cancellationToken).ConfigureAwait(false);
        if (combos is null)
        {
            return [];
        }

        return combos.IncludedCombos.Select(combo => combo.CardNames).ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(
        IReadOnlyCollection<string> cardNames,
        CancellationToken cancellationToken = default)
        => _categoryKnowledge is null
            ? EmptyCategories
            : await _categoryKnowledge.GetCategoriesForNamesAsync(cardNames, cancellationToken).ConfigureAwait(false);
}
