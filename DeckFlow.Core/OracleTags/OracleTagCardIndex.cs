using System.Collections.ObjectModel;
using DeckFlow.Core.Normalization;

namespace DeckFlow.Core.OracleTags;

/// <summary>An oracle-tag snapshot searchable by full card name or individual face name.</summary>
public sealed class OracleTagCardIndex
{
    private readonly Dictionary<string, IReadOnlyList<string>> _faces;
    private readonly Dictionary<string, IReadOnlyList<string>> _foldedNames;

    internal OracleTagCardIndex(Dictionary<string, IReadOnlyList<string>> cards,
        DateTimeOffset generatedAtUtc, string sourceUpdatedAt)
    {
        Cards = new ReadOnlyDictionary<string, IReadOnlyList<string>>(cards);
        GeneratedAtUtc = generatedAtUtc.ToUniversalTime();
        SourceUpdatedAt = sourceUpdatedAt;
        _faces = cards.Where(card => card.Key.Contains(" // ", StringComparison.Ordinal))
            .SelectMany(card => card.Key.Split(" // ")
                .Select(face => (Name: face, Tags: card.Value)))
            .GroupBy(face => face.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => SortTags(group.SelectMany(face => face.Tags)),
                StringComparer.OrdinalIgnoreCase);
        _foldedNames = cards.Concat(_faces)
            .Select(card => (Name: card.Key, Folded: AccentFold.Fold(card.Key), Tags: card.Value))
            .Where(card => card.Folded != card.Name.ToLowerInvariant().Trim())
            .GroupBy(card => card.Folded, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => SortTags(group.SelectMany(card => card.Tags)),
                StringComparer.Ordinal);
    }

    /// <summary>Normalized tags keyed by full card name.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Cards { get; }

    /// <summary>When the snapshot was generated, in UTC.</summary>
    public DateTimeOffset GeneratedAtUtc { get; }

    /// <summary>When Scryfall last updated the oracle-tag bulk data, if available.</summary>
    public string SourceUpdatedAt { get; }

    /// <summary>Returns sorted tags for a case-insensitive name match with an accent-insensitive fallback, or an empty list.</summary>
    public IReadOnlyList<string> Lookup(string cardName)
    {
        cardName = cardName.Trim();
        return Cards.GetValueOrDefault(cardName)
            ?? _faces.GetValueOrDefault(cardName)
            ?? _foldedNames.GetValueOrDefault(AccentFold.Fold(cardName))
            ?? [];
    }

    internal static IReadOnlyList<string> SortTags(IEnumerable<string> tags) =>
        Array.AsReadOnly(tags.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray());
}
