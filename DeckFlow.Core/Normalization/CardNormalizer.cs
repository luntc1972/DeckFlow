using System.Globalization;
using System.Text.RegularExpressions;

namespace DeckFlow.Core.Normalization;

/// <summary>
/// Normalizes card names for cross-source comparisons.
/// </summary>
public static partial class CardNormalizer
{
    /// <summary>Compares normalized card names without regard to accents.</summary>
    public static bool EqualsIgnoringAccents(string firstName, string secondName) =>
        CultureInfo.InvariantCulture.CompareInfo.Compare(Normalize(firstName), Normalize(secondName), CompareOptions.IgnoreNonSpace) == 0;

    /// <summary>
    /// Normalizes a card name by trimming, lowercasing, and removing printing-specific punctuation.
    /// </summary>
    /// <param name="cardName">Card name to normalize.</param>
    /// <returns>The normalized card name.</returns>
    public static string Normalize(string cardName)
    {
        ArgumentNullException.ThrowIfNull(cardName);

        var normalized = cardName.Trim().ToLowerInvariant();
        normalized = normalized.Replace("★", string.Empty, StringComparison.Ordinal);
        normalized = normalized.Replace("*f*", string.Empty, StringComparison.OrdinalIgnoreCase);
        normalized = normalized.Replace(" // ", " / ", StringComparison.Ordinal);

        var splitIndex = normalized.IndexOf(" / ", StringComparison.Ordinal);
        if (splitIndex >= 0)
        {
            normalized = normalized[..splitIndex];
        }

        normalized = PunctuationRegex().Replace(normalized, " ");
        normalized = MultiSpaceRegex().Replace(normalized, " ").Trim();
        return normalized.Trim();
    }

    /// <summary>The standard separator between card faces.</summary>
    private const string FaceSeparator = "//";

    /// <summary>The alternate separator between card faces.</summary>
    private const string AlternateFaceSeparator = " / ";

    /// <summary>Checks whether a card name contains a recognized face separator.</summary>
    public static bool HasFaceSeparator(string name) =>
        name.Contains(FaceSeparator, StringComparison.Ordinal) || name.Contains(AlternateFaceSeparator, StringComparison.Ordinal);

    /// <summary>Splits a card name into its ordered faces, collapsing an equivalent pair.</summary>
    public static string[] SplitNameFaces(string name, Func<string, string, bool> facesEqual)
    {
        var faces = name.Replace(AlternateFaceSeparator, FaceSeparator, StringComparison.Ordinal)
            .Split(FaceSeparator, StringSplitOptions.TrimEntries);

        // Scryfall repeats the face on some printings.
        return faces.Length == 2 && facesEqual(faces[0], faces[1]) ? [faces[0]] : faces;
    }

    [GeneratedRegex(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex(@"[^\p{L}\p{N}\s]", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex PunctuationRegex();
}
