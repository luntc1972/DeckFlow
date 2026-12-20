using System.Text.RegularExpressions;

namespace DeckFlow.Core.Integration;

/// <summary>Converts card names to EDHREC slugs.</summary>
public static partial class EdhrecSlug
{
    /// <summary>
    /// Converts a card name to the slug format EDHREC expects.
    /// </summary>
    /// <param name="cardName">Card name to slugify.</param>
    public static string Slugify(string cardName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardName);

        var compact = cardName.Trim().ToLowerInvariant();
        compact = compact.Replace("//", " ");
        compact = compact.Replace('/', ' ');
        compact = NonSlugCharactersRegex().Replace(compact, string.Empty);
        compact = WhitespaceRegex().Replace(compact, "-");
        return compact.Trim('-');
    }

    [GeneratedRegex("[^a-z0-9\\s-]", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex NonSlugCharactersRegex();

    [GeneratedRegex("\\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();
}
