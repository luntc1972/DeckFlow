using DeckFlow.Core.Integration;
using DeckFlow.Core.Models;

namespace DeckFlow.Core.Manabase;

/// <summary>
/// Core implementation of <see cref="IManabaseRoleEvidenceProvider"/>: wraps the optional Commander Spellbook
/// service and a host-supplied category lookup and projects only what plan-role tagging needs.
/// </summary>
public sealed class ManabaseRoleEvidenceProvider : IManabaseRoleEvidenceProvider
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> EmptyCategories =
        new Dictionary<string, IReadOnlyList<string>>();

    private readonly Func<IReadOnlyCollection<string>, CancellationToken, Task<IReadOnlyDictionary<string, IReadOnlyList<string>>>>? _getCategoriesForNamesAsync;
    private readonly ICommanderSpellbookService? _spellbook;

    /// <summary>Creates the provider. A null source behaves as that source being absent.</summary>
    /// <param name="getCategoriesForNamesAsync">Host category lookup; <see langword="null"/> yields no categories.</param>
    /// <param name="spellbook">Commander Spellbook service; <see langword="null"/> yields no combos.</param>
    public ManabaseRoleEvidenceProvider(
        Func<IReadOnlyCollection<string>, CancellationToken, Task<IReadOnlyDictionary<string, IReadOnlyList<string>>>>? getCategoriesForNamesAsync,
        ICommanderSpellbookService? spellbook)
    {
        _getCategoriesForNamesAsync = getCategoriesForNamesAsync;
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
        => _getCategoriesForNamesAsync is null
            ? EmptyCategories
            : await _getCategoriesForNamesAsync(cardNames, cancellationToken).ConfigureAwait(false);
}
