using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCardProfiler;

namespace DeckFlow.Core.Goldfish;

/// <summary>Recognizes the interaction described by a card’s rules text.</summary>
internal static class GoldfishAnswerWording
{
    private static readonly Regex CounterTarget = Pattern(@"\bcounter target (?<types>[\w, ]{1,120}?) spell\b");
    private static readonly Regex RepeatedSpellTypes = Pattern(@"\bcounter target (?:instant spell, sorcery|sorcery spell, instant) spell\b");
    private static readonly string[] TypeSeparators = [", or ", ", ", " or "];

    private const string PermanentTypes = "creature|permanent|artifact|enchantment|planeswalker";
    private const string OwnerTarget = $@"(?:[^,]|,(?= (?:or )?(?:{PermanentTypes}|land)\b)){{1,160}}?";

    private static readonly Regex RemovalTarget = Pattern(
        @"\b(?:destroy|exile) (?:up to one )?target (?<target>[^,]{1,160})(?=,|$)"
        + $@"|\breturn target (?<target>{OwnerTarget}) to (?:its|their) owner['’]s hand\b"
        + $@"|\bthe owner of target (?<target>{OwnerTarget}) (?:shuffles it into|puts it) [^,]{{1,120}}?\blibrary\b");
    private static readonly Regex PermanentType = Pattern(
        $@"\b(?:{PermanentTypes})\b(?!(?: or (?:{PermanentTypes})){{0,4}} spell\b)");
    private static readonly Regex ExcludedTarget = Pattern(@"\b(?:you control|you own|cards?|graveyards?)\b");

    private static readonly Regex TemporaryHexproof = Pattern(
        @"\Atarget (?:(?<creature>creature)|(?<artifact>artifact)|(?<nonland>nonland )?permanent)"
        + @"(?: you control)? gains hexproof until end of turn\.\z");

    // Only the simple, single-effect spell can be resolved from this classification.
    // The controller always chooses one of their own permanents for this defense.
    internal static GoldfishTargetProfile.Subject? HexproofTarget(string text)
    {
        Match match = TemporaryHexproof.Match(text.Trim());
        if (!match.Success)
        {
            return null;
        }
        if (match.Groups["creature"].Success)
        {
            return GoldfishTargetProfile.Subject.Creature;
        }
        if (match.Groups["artifact"].Success)
        {
            return GoldfishTargetProfile.Subject.Artifact;
        }
        return match.Groups["nonland"].Success
            ? GoldfishTargetProfile.Subject.NonlandPermanent : GoldfishTargetProfile.Subject.Permanent;
    }

    /// <summary>Identifies wording that can counter a spell.</summary>
    internal static bool IsCounterspell(string sentence)
    {
        Match match = CounterTarget.Match(sentence);
        if (!match.Success)
        {
            return false;
        }

        string[] types = match.Groups["types"].Value.ToLowerInvariant().Split(TypeSeparators, StringSplitOptions.None);
        return types.Contains("noncreature") || types.Contains("nonartifact")
            || (types.Contains("instant") && types.Contains("sorcery"))
            || RepeatedSpellTypes.IsMatch(sentence);
    }

    /// <summary>Identifies wording that can remove a permanent.</summary>
    internal static bool IsRemoval(string sentence) =>
        RemovalTarget.Matches(sentence).Any(match =>
        {
            string target = match.Groups["target"].Value;
            int attachmentIndex = target.IndexOf(" attached to ", StringComparison.OrdinalIgnoreCase);
            string targetTypeText = attachmentIndex < 0 ? target : target[..attachmentIndex];
            return PermanentType.IsMatch(targetTypeText) && !ExcludedTarget.IsMatch(target);
        });
}
