using System.Text.RegularExpressions;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Loading;

namespace DeckFlow.Core.Agent;

/// <summary>Pairing mechanics layered over the existing individual commander eligibility rules.</summary>
internal static class AgentCommanderPairEligibility
{
    internal static bool IsKnown(AgentCommanderFacts? facts) =>
        facts is not null
        && !string.IsNullOrWhiteSpace(facts.TypeLine)
        && facts.OracleText is not null
        && facts.Keywords is not null
        && facts.FaceTexts is not null
        && facts.Keywords.All(keyword => keyword is not null)
        && facts.FaceTexts.All(text => text is not null);

    internal static bool IsEligible(AgentCommanderFacts facts)
    {
        // Why: Only the front face supplies a card's commander characteristics.
        var typeLine = FrontTypeLine(facts);
        var oracleText = facts.FaceTexts!.Count >= 2 ? facts.FaceTexts[0]! : facts.OracleText!;
        return CommanderEligibility.IsEligible(typeLine, oracleText, facts.HasPowerToughness)
            || oracleText.Contains("can be your commander", StringComparison.OrdinalIgnoreCase)
            || IsCreatureOutsideBattlefield(typeLine, oracleText);
    }

    private static bool IsCreatureOutsideBattlefield(string typeLine, string oracleText) =>
        // Why: Grist's Oracle ability makes it a legendary creature in the command zone.
        CommanderEligibility.IsLegendaryType(typeLine, "Planeswalker")
        && Regex.IsMatch(oracleText,
            @"^As long as [^\r\n]+? isn['’]t on the battlefield, it['’]s a [0-9]+/[0-9]+(?: [a-z-]+)* creature(?: in addition to its other types)?\.",
            RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static bool IsBackground(AgentCommanderFacts facts) =>
        CommanderEligibility.IsLegendaryType(FrontTypeLine(facts), "Enchantment")
        && TypeTokens(facts).Contains("Background", StringComparer.OrdinalIgnoreCase);

    internal static bool IsCompatible(AgentCommanderFacts first, string firstName, AgentCommanderFacts second, string secondName)
    {
        var firstPartnerGroups = PartnerGroups(first).ToArray();
        var secondPartnerGroups = PartnerGroups(second).ToArray();
        return firstPartnerGroups.Intersect(secondPartnerGroups, StringComparer.Ordinal).Any()
            || (firstPartnerGroups.Length == 0 && secondPartnerGroups.Length == 0
                && HasUnrestrictedPartner(first) && HasUnrestrictedPartner(second))
            || (PartnersWith(first, secondName) && PartnersWith(second, firstName))
            || (HasAbility(first, "Friends forever") && HasAbility(second, "Friends forever"))
            || (HasAbility(first, "Choose a Background") && IsBackground(second))
            || (HasAbility(second, "Choose a Background") && IsBackground(first))
            || (HasAbility(first, "Doctor's companion") && IsDoctor(second))
            || (HasAbility(second, "Doctor's companion") && IsDoctor(first));
    }

    private static bool IsDoctor(AgentCommanderFacts facts)
    {
        var types = TypeTokens(facts);
        return CommanderEligibility.IsLegendaryType(FrontTypeLine(facts), "Creature")
            && types.Length == 3
            && new[] { "Time", "Lord", "Doctor" }.All(type => types.Contains(type, StringComparer.OrdinalIgnoreCase));
    }

    private static string FrontTypeLine(AgentCommanderFacts facts) =>
        facts.TypeLine!.Split(" // ", StringSplitOptions.None)[0];

    private static string[] TypeTokens(AgentCommanderFacts facts)
    {
        var typeLine = FrontTypeLine(facts);
        var separator = typeLine.IndexOf('—');
        return separator < 0
            ? []
            : typeLine[(separator + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static bool HasUnrestrictedPartner(AgentCommanderFacts facts) =>
        HasAbility(facts, "Partner")
        && !AbilityLines(facts).Any(line => line.Equals("Partner with", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Partner with ", StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> PartnerGroups(AgentCommanderFacts facts)
    {
        const string emDashPrefix = "Partner—";
        const string hyphenPrefix = "Partner - ";
        foreach (var line in OracleLines(facts))
        {
            var ability = line.Split(" (", 2, StringSplitOptions.None)[0].Trim();
            if (ability.Length > emDashPrefix.Length && ability.StartsWith(emDashPrefix, StringComparison.OrdinalIgnoreCase))
            {
                yield return ability[emDashPrefix.Length..].Trim();
            }
            else if (ability.Length > hyphenPrefix.Length && ability.StartsWith(hyphenPrefix, StringComparison.OrdinalIgnoreCase))
            {
                yield return ability[hyphenPrefix.Length..].Trim();
            }
        }
    }

    private static bool HasAbility(AgentCommanderFacts facts, string ability) =>
        AbilityLines(facts).Any(line => string.Equals(line, ability, StringComparison.OrdinalIgnoreCase));

    private static bool PartnersWith(AgentCommanderFacts facts, string name)
    {
        const string prefix = "Partner with ";
        var fullName = CommanderSearchKey.Normalize(name);
        var frontName = CommanderSearchKey.Normalize(name.Split(" // ", StringSplitOptions.None)[0]);
        return AbilityLines(facts)
            .Where(line => line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(line => CommanderSearchKey.Normalize(line[prefix.Length..]))
            .Any(target => target is not null && (target == fullName || target == frontName));
    }

    private static IEnumerable<string> AbilityLines(AgentCommanderFacts facts) =>
        facts.Keywords!.Concat(OracleLines(facts))
            .Select(line => line.Replace('’', '\'').Split(" (", 2, StringSplitOptions.None)[0].Trim());

    private static IEnumerable<string> OracleLines(AgentCommanderFacts facts) =>
        facts.FaceTexts!.Prepend(facts.OracleText)
            .SelectMany(text => text!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
