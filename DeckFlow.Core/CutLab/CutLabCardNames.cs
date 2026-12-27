using DeckFlow.Core.Normalization;

namespace DeckFlow.Core.CutLab;

/// <summary>Centralizes normalized card identity and last-wins lookups across Cut Lab calculations.</summary>
public static class CutLabCardNames
{
    /// <summary>Gets the comparer used for normalized card-name keys.</summary>
    public static StringComparer Comparer { get; } = StringComparer.Ordinal;

    /// <summary>Formats canonical MDFC separators for display in card names and sentences.</summary>
    internal static string ToDisplayName(string? text)
    {
        // Why: Display-only formatting keeps canonical card identity unchanged.
        return text?.Replace(" // ", " / ", StringComparison.Ordinal) ?? string.Empty;
    }

    /// <summary>Returns the canonical normalized identity key for a card name.</summary>
    /// <param name="cardName">The card name to normalize.</param>
    /// <returns>The normalized card-name key.</returns>
    public static string Normalize(string cardName)
    {
        ArgumentNullException.ThrowIfNull(cardName);

        // Why: Canonical ASCII names need neither regex passes nor string rewrites.
        bool alreadyNormal = true;
        for (int index = 0; index < cardName.Length; index++)
        {
            char character = cardName[index];
            if (character is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                continue;
            }

            if (character == ' ' && index > 0 && index < cardName.Length - 1 && cardName[index - 1] != ' ')
            {
                continue;
            }

            alreadyNormal = false;
            break;
        }

        return alreadyNormal ? cardName : CardNormalizer.Normalize(cardName);
    }

    /// <summary>
    /// Returns distinct card names ordered using ordinal, case-insensitive comparison.
    /// </summary>
    /// <param name="names">The card names to deduplicate and order.</param>
    /// <returns>The distinct names in ordinal, case-insensitive order.</returns>
    internal static IOrderedEnumerable<string> DistinctAndOrderNames(this IEnumerable<string> names)
        => names
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Indexes source items by normalized card name, retaining the last item for each key.
    /// </summary>
    /// <typeparam name="TSource">The source item type.</typeparam>
    /// <param name="source">The items to index in enumeration order.</param>
    /// <param name="keySelector">Selects the card name to normalize for each item.</param>
    /// <returns>A dictionary of source items using the shared card-name comparer.</returns>
    public static Dictionary<string, TSource> ToLastWinsDictionary<TSource>(
        IEnumerable<TSource> source,
        Func<TSource, string> keySelector)
        => ToLastWinsDictionary(source, keySelector, item => item);

    /// <summary>Builds a card-name dictionary of projected values in which a later item replaces an earlier one with the same name.</summary>
    /// <typeparam name="TSource">The source item type.</typeparam>
    /// <typeparam name="TValue">The stored value type.</typeparam>
    /// <param name="source">The items to index in enumeration order.</param>
    /// <param name="keySelector">Selects the card name to normalize for each item.</param>
    /// <param name="valueSelector">Selects the value stored for each item.</param>
    /// <returns>A dictionary of projected values using the shared card-name comparer.</returns>
    public static Dictionary<string, TValue> ToLastWinsDictionary<TSource, TValue>(
        IEnumerable<TSource> source,
        Func<TSource, string> keySelector,
        Func<TSource, TValue> valueSelector)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(valueSelector);

        Dictionary<string, TValue> dictionary = new(Comparer);
        foreach (TSource item in source)
        {
            dictionary[Normalize(keySelector(item))] = valueSelector(item);
        }

        return dictionary;
    }

    internal static string JoinCardNames(IReadOnlyList<string> cardNames)
        => cardNames.Count switch
        {
            0 => string.Empty,
            1 => cardNames[0],
            2 => $"{cardNames[0]} and {cardNames[1]}",
            _ => $"{string.Join(", ", cardNames.Take(cardNames.Count - 1))} and {cardNames[^1]}",
        };
}
