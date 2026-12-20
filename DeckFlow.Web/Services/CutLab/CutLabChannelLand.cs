using System.Text.RegularExpressions;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Extracts Channel abilities from lands for CutLab role assignment and simulation.</summary>
internal static partial class CutLabChannelLand
{
    /// <summary>Returns the Channel rules text and printed activation mana value for a land, when present.</summary>
    internal static (string Oracle, int ManaValue)? GetAbility(CardFact fact)
    {
        if (!fact.IsInstantSpeed || !CutLabLockRules.IsLand(fact.TypeLine))
        {
            return null;
        }

        Match match = ChannelAbility().Match(fact.FrontOracleText);
        // Why: The simulator does not track legendary creatures in play for the Channel discount.
        return match.Success
            ? (match.Groups["oracle"].Value, ManaCostParser.Parse(match.Groups["cost"].Value).ManaValue)
            : null;
    }

    [GeneratedRegex(@"^Channel[ \t]*[—–-][ \t]*(?<cost>(?:\{[^{}\r\n]+\})+)(?<oracle>[^\r\n]*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex ChannelAbility();
}
