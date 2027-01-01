using System.Text.RegularExpressions;
using DeckFlow.Core.Parsing;

namespace DeckFlow.Web.Services;

/// <summary>Extracts card names from pasted deck lists.</summary>
public static partial class PastedCardNames
{
    /// <summary>Reads distinct names in first-use order, removing deck-list counts and printing details.</summary>
    public static IReadOnlyList<string> Read(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        using var reader = new StringReader(text);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            var name = line.Trim();
            var match = QuantityPrefix.Pattern().Match(name);
            var quantity = match.Groups["quantity"].Value;
            // Keep out-of-range numbers as part of the card name, such as 1996 World Champion.
            if (match.Success && QuantityPrefix.TryParseQuantity(quantity, out _))
            {
                name = match.Groups["rest"].Value;
            }

            name = FoilSuffix().Replace(name, string.Empty);
            name = PrintingSuffix().Replace(name, string.Empty).Trim();
            if (name.Length != 0 && seen.Add(name))
            {
                names.Add(name);
            }
        }

        return names;
    }

    [GeneratedRegex(@"(?:\s*(?:\*F\*|\*E\*|★))+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FoilSuffix();

    [GeneratedRegex(@"\s+\([^)]+\)\s+\S+$")]
    private static partial Regex PrintingSuffix();
}
