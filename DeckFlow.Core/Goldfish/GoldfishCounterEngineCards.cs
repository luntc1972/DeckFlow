using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Binds exact printed abilities and checks counter targets.</summary>
internal static class GoldfishCounterEngineCards
{
    // Rosie is a white creature. Hexproof and protection from unrelated colors allow her ability.
    private static readonly Regex RosieTargetProtection = new(
        @"(?:^|\n|,\s*)(?:shroud\b|protection from (?:[^\n.]*\bfrom )?(?:white|creatures|everything|all colors|halflings|peasants|legendary creatures|monocolored|mana value [123] or greater)\b)|can't be the target of (?:spells or abilities(?! your opponents control)|nongreen spells or abilities from nongreen sources)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex UnresolvedTargetProtection = new(
        @"(?:^|\n|,\s*)(?:shroud|protection from)\b|can't be the target of spells or abilities",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Bind all listed effects together so partial Oracle matches leave coverage untouched.</summary>
    internal static bool Read(IReadOnlyList<GoldfishPrintedAbility> abilities, CardType types, string[] lines, string rawOracle,
        ref IReadOnlyList<Effect> effects, ref IReadOnlyList<int> effectLines, Dictionary<int, List<(int Start, int End)>> reads)
    {
        if (abilities.Count == 0)
        {
            return false;
        }

        var matched = new int[abilities.Count];
        string[]? rawLines = HasQuotes(rawOracle) ? rawOracle.Split('\n', StringSplitOptions.TrimEntries) : null;
        for (int i = 0; i < abilities.Count; i++)
        {
            var ability = abilities[i];
            if ((types & ability.RequiredTypes) != ability.RequiredTypes)
            {
                return false;
            }

            // The profiler strips quoted abilities. A common visible prefix cannot identify the quoted grant.
            bool quoted = HasQuotes(ability.Line);
            string text = quoted ? GoldfishCardProfiler.RuleLine(ability.Line) : ability.Line;
            if (quoted ? rawLines is null || !rawLines.Contains(ability.Line, StringComparer.Ordinal)
                : rawLines is not null && rawLines.Any(line => HasQuotes(line) && GoldfishCardProfiler.RuleLine(line) == text))
            {
                return false;
            }

            int index = Array.IndexOf(lines, text);
            if (index < 0 || Array.LastIndexOf(lines, text) != index || matched.AsSpan(0, i).Contains(index)
                || effectLines.Contains(index))
            {
                return false;
            }
            matched[i] = index;
        }

        var combined = new List<Effect>(effects.Count + abilities.Count);
        combined.AddRange(effects);
        foreach (var ability in abilities)
        {
            combined.Add(ability.Effect);
            if (ability.AdditionalEffect is { } additional)
            {
                combined.Add(additional);
            }
        }
        effects = combined.ToArray();
        effectLines = [.. effectLines.Concat(matched).Order()];
        foreach (int index in matched)
        {
            reads[index] = [(0, lines[index].Length)];
        }
        return true;
    }

    private static bool HasQuotes(string text) => text.Contains('"') || text.Contains('“') || text.Contains('”');

    /// <summary>Checks the entering creature against the current evolve thresholds.</summary>
    internal static bool CanEvolve(GoldfishPlayer player, Permanent source, Permanent? entrant) =>
        entrant is { Creature: true } && entrant != source && source is { Creature: true, Removed: false }
        && (GoldfishEffects.Power(player, entrant) > GoldfishEffects.Power(player, source)
            || GoldfishEffects.Toughness(player, entrant) > GoldfishEffects.Toughness(player, source));

    /// <summary>Checks whether the permanent can receive the modeled power counter.</summary>
    internal static bool CanTargetForCounter(Permanent source, Permanent target) =>
        source.Card.Name == "Rosie Cotton of South Lane"
            ? !RosieTargetProtection.IsMatch(target.Card.OracleText)
            : !source.Card.Effects.Any(effect => effect.Kind is EffectKind.SacrificeArtifactForCounter or EffectKind.TargetCreatureCounter
                || effect is { Kind: EffectKind.OtherCreatureCounter, Trigger: Trigger.ClueSacrificed })
                || !UnresolvedTargetProtection.IsMatch(target.Card.OracleText);
}
