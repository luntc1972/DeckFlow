using System.Text.RegularExpressions;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Grants closing-power roles to pieces of qualifying complete combos.</summary>
public static partial class CutLabComboWinconPass
{
    [GeneratedRegex(@"\bfor (?:(?:each|target|an) )?opponents?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OpponentBenefit();

    /// <summary>Determines whether a Spellbook result represents closing power.</summary>
    public static bool IsQualifyingResult(string result)
    {
        string normalized = result.Trim();
        StringComparison comparison = StringComparison.OrdinalIgnoreCase;
        if (normalized.Contains("win the game", comparison)
            || normalized.Contains("infinite damage", comparison)
            || normalized.Contains("infinite combat damage", comparison)
            || normalized.Contains("infinite life loss", comparison)
            || normalized.Contains("infinite lifeloss", comparison)
            || normalized.Contains("infinite drain", comparison)
            || normalized.Contains("each opponent loses", comparison))
        {
            return true;
        }

        return normalized.StartsWith("Infinite ", comparison)
            && !normalized.Contains("mana", comparison)
            && !normalized.Contains("Treasure", comparison)
            && !normalized.Contains("Powerstone", comparison)
            && !OpponentBenefit().IsMatch(normalized);
    }

    /// <summary>Adds the wincons role for qualifying complete combos when data is available.</summary>
    public static IReadOnlyList<string> Apply(
        bool comboDataAvailable,
        CutLabCardComboMembership? membership,
        IReadOnlyList<string> roles)
    {
        if (!comboDataAvailable || membership is null || roles.Contains("wincons")
            || !membership.CompleteCombos.Any(combo => combo.Results.Any(IsQualifyingResult)))
        {
            return roles;
        }

        HashSet<string> updated = new(roles, StringComparer.OrdinalIgnoreCase);
        updated.Remove(CutLabRoleKeys.Residual);
        updated.Add("wincons");
        return CutLabRoleOverrideRules.CanonicalOrder.Where(updated.Contains).ToArray();
    }
}
