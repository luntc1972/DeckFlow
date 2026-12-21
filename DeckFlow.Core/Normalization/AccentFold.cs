using System.Globalization;
using System.Text;

namespace DeckFlow.Core.Normalization;

/// <summary>Folds accents and case for name matching.</summary>
public static class AccentFold
{
    /// <summary>Returns a trimmed, lowercase value with nonspacing marks removed.</summary>
    public static string Fold(string value)
    {
        try
        {
            var decomposed = value.Normalize(NormalizationForm.FormD);
            var builder = new StringBuilder(decomposed.Length);
            foreach (var character in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                {
                    builder.Append(character);
                }
            }

            return builder.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant().Trim();
        }
        catch (ArgumentException)
        {
            return value.ToLowerInvariant().Trim();
        }
    }
}
