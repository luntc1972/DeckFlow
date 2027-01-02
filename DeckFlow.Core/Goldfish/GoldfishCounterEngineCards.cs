using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Binds exact printed abilities and checks counter targets.</summary>
internal static class GoldfishCounterEngineCards
{
    private static readonly Regex CreatureRestrictionGrant = new(
        @"^(?<other>other )?creatures you control (?:have (?<keywords>[^.\n]+)|(?<keywords>can't be the targets? of [^.\n]+))\.?(?:[ \t]*\([^\n]*\))?\r?$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex CounterTargetRestriction = new(
        @"(?:^|\n|,\s*)(?:shroud\b|(?:(?<hexproof>hexproof)\b|(?<protection>protection)(?= from ))(?: from (?<quality>[^,.\n(]+)(?:,\s*(?:and )?from (?<quality>[^,.\n(]+))*)?)"
        + @"|can't be the targets? of (?:spells or abilities(?! your opponents control)|(?<nongreen>nongreen spells or abilities from nongreen sources))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Bind all listed effects together so partial Oracle matches leave coverage untouched.</summary>
    internal static bool Read(IReadOnlyList<GoldfishPrintedAbility> abilities, CardType types, string[] lines, string rawOracle,
        ref IReadOnlyList<Effect> effects, ref IReadOnlyList<int> effectLines, Dictionary<int, List<(int Start, int End)>> reads, string? printedCost = null)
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
            if ((types & ability.RequiredTypes) != ability.RequiredTypes
                || ability.Effect.VariableSearch is { } search && search.Cost != printedCost)
            {
                return false;
            }

            // The profiler strips quoted abilities. A common visible prefix cannot identify the quoted grant.
            bool quoted = HasQuotes(ability.Line);
            string text = quoted ? GoldfishCardProfiler.RuleLine(ability.Line) : ability.Line;
            if (ability.AlternateLine is { } alternate && Array.IndexOf(lines, alternate) >= 0)
            {
                if (Array.IndexOf(lines, text) >= 0)
                {
                    return false;
                }
                text = alternate;
            }
            if (quoted ? rawLines is null || !rawLines.Contains(ability.Line, StringComparer.Ordinal)
                : rawLines is not null && rawLines.Any(line => HasQuotes(line) && GoldfishCardProfiler.RuleLine(line) == text
                    && !MatchesTokenReminder(ability.Effect, text, line)))
            {
                return false;
            }

            int index = Array.IndexOf(lines, text);
            if (index < 0 || Array.LastIndexOf(lines, text) != index || matched.AsSpan(0, i).Contains(index)
                || effectLines.Contains(index))
            {
                return false;
            }
            if (ability.FollowingLines is { } following)
            {
                // Keep the full instruction together. Only supported modes count as read.
                if (lines.Length != index + 1 + following.Length || !lines.AsSpan(index + 1).SequenceEqual(following)
                    || effectLines.Any(i => i > index))
                {
                    return false;
                }
            }
            if (ability.Effect.Kind is EffectKind.Offspring or EffectKind.LifeForMana)
            {
                string? reminder = ability.Effect.Kind == EffectKind.Offspring
                    ? $"{text} (You may pay an additional {text["Offspring ".Length..]} as you cast this spell. "
                        + "If you do, when this creature enters, create a 1/1 token copy of it.)"
                    : null;
                if (!rawOracle.Split('\n', StringSplitOptions.TrimEntries).Any(raw => raw == text || raw == reminder))
                {
                    return false;
                }
            }
            if ((ability.Effect.EndStepDamage is not null || ability.Effect.EndStepRewards is not null)
                && !rawOracle.Split('\n', StringSplitOptions.TrimEntries).Contains(text, StringComparer.Ordinal))
            {
                return false;
            }
            if (ability.RequiredTypes == CardType.Instant)
            {
                const string Reminder = " (While they're phased out, they're treated as though they don't exist. They phase in before you untap during your untap step.)";
                string raw = rawOracle.Trim().ReplaceLineEndings("\n").Replace('’', '\'');
                string suffix = ability.Effect.ExileLine is { } exile ? "\n" + exile : "";
                if (types != CardType.Instant || index != 0 || abilities.Count != 1 || effects.Count != 0
                    || (raw != text + suffix && (ability.Effect.Kind != EffectKind.ProtectUntilUntap || raw != text + Reminder + suffix)))
                {
                    return false;
                }
                if (suffix.Length != 0)
                {
                    if (lines.Length != 2 || lines[1] != ability.Effect.ExileLine)
                    {
                        return false;
                    }
                    reads[1] = [(0, lines[1].Length)];
                }
            }
            if ((ability.RequiredTypes & CardType.Spacecraft) != 0)
            {
                // A separate ability can inherit a previous tier. Check the live tier as well as the printed words.
                int charge = 0;
                for (int j = 0; j <= index; j++)
                {
                    GoldfishOracle.ReadTier(lines[j], true, ref charge);
                }
                const string Reminder = " (Treat them and anything attached to them as though they don’t exist until your next turn.)";
                if (charge != ability.Effect.MinimumCharge
                    || !rawOracle.Split('\n', StringSplitOptions.TrimEntries).Any(line => line == ability.Line
                        || (ability.Effect.Kind == EffectKind.PhaseOutWithAlly && line.Replace('’', '\'') == ability.Line + Reminder.Replace('’', '\''))))
                {
                    return false;
                }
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
        for (int i = 0; i < abilities.Count; i++)
        {
            if (abilities[i].FollowingLines is not null)
            {
                for (int j = 0; j < abilities[i].Effect.Rewards!.Length; j++)
                {
                    int mode = matched[i] + 1 + j;
                    reads[mode] = [(0, lines[mode].Length)];
                }
            }
        }
        foreach (int index in matched)
        {
            int length = (types & CardType.Spacecraft) != 0 && GoldfishStation.TryTier(lines[index], out _, out string body)
                ? body.Length : lines[index].Length;
            reads[index] = [(0, length)];
        }
        return true;
    }

    // Token reminder text quotes the token's own ability. Accept only that complete
    // suffix on a rule creating the same token, never a different quoted instruction.
    private static bool MatchesTokenReminder(Effect effect, string text, string raw)
    {
        const string Food = " (It's an artifact with \"{2}, {T}, Sacrifice this token: You gain 3 life.\")";
        const string FoodArtifact = " (It's an artifact with \"{2}, {T}, Sacrifice this artifact: You gain 3 life.\")";
        const string Treasure = " (It's an artifact with \"{T}, Sacrifice this token: Add one mana of any color.\")";
        const string TreasureArtifact = " (It's an artifact with \"{T}, Sacrifice this artifact: Add one mana of any color.\")";
        if (!raw.StartsWith(text, StringComparison.Ordinal))
        {
            return false;
        }
        ReadOnlySpan<char> suffix = raw.AsSpan(text.Length);
        return effect.Kind switch
        {
            EffectKind.Food when effect.Amount == 1 && text.EndsWith(" a Food token.", StringComparison.Ordinal) => suffix is Food or FoodArtifact,
            EffectKind.ReplaceTokens when effect.Replacement is { Inputs: 0 } replacement
                && replacement.Outputs == GoldfishTokenReplacement.Bit(GoldfishTokenType.Food) => suffix is Food or FoodArtifact,
            EffectKind.Treasure when effect.Amount == 1
                && text.EndsWith(" a tapped Treasure token.", StringComparison.Ordinal) => suffix is Treasure or TreasureArtifact,
            EffectKind.LoseLifeAndCreateTreasure or EffectKind.OpponentDrawTax => suffix is Treasure or TreasureArtifact,
            _ => false,
        };
    }

    private static bool HasQuotes(string text) => text.Contains('"') || text.Contains('“') || text.Contains('”');

    /// <summary>Checks the entering creature against the current evolve thresholds.</summary>
    internal static bool CanEvolve(GoldfishPlayer player, Permanent source, Permanent? entrant) =>
        entrant is { Creature: true } && entrant != source && source is { Creature: true, Removed: false }
        && (GoldfishEffects.Power(player, entrant) > GoldfishEffects.Power(player, source)
            || GoldfishEffects.Toughness(player, entrant) > GoldfishEffects.Toughness(player, source));

    /// <summary>Checks whether the permanent can receive the modeled power counter.</summary>
    internal static bool CanTargetForCounter(Permanent source, Permanent target) =>
        CanTarget(new AbilitySource(source.Card, source.Creature, source.Artifact), target, opposing: false);

    private readonly record struct AbilitySource(GoldfishCard Card, bool Creature, bool Artifact, bool SpellDamage = false);

    internal static bool CanTargetFromHand(GoldfishCard source, Permanent target, bool opposing) =>
        CanTarget(new AbilitySource(source, source.IsCreature, source.Types.HasFlag(CardType.Artifact)), target, opposing);

    internal static bool CanTargetFromHand(GoldfishPlayer player, GoldfishCard source, Permanent target)
    {
        var origin = new AbilitySource(source, source.IsCreature, source.Types.HasFlag(CardType.Artifact));
        return CanTarget(origin, target, opposing: false)
            && (!target.Creature || AllowsCreatureGrants(player, origin, target));
    }

    internal static bool CanTargetControlledCreature(GoldfishPlayer player, Permanent source, Permanent target)
    {
        var origin = new AbilitySource(source.Card, source.Creature, source.Artifact);
        if (!CanTarget(origin, target, opposing: false))
        {
            return false;
        }
        return AllowsCreatureGrants(player, origin, target);
    }

    internal static bool CanReceiveSpellDamage(GoldfishPlayer player, GoldfishCard spell, Permanent target)
    {
        var origin = new AbilitySource(spell, false, false, SpellDamage: true);
        return AllowsInteraction(origin, target.Card.OracleText, opposing: false)
            && AllowsCreatureGrants(player, origin, target);
    }

    private static bool AllowsCreatureGrants(GoldfishPlayer player, AbilitySource origin, Permanent target)
    {
        foreach (var grant in player.Board)
        {
            if (grant.Removed || !grant.Card.OracleText.Contains("creatures you control", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            foreach (Match match in CreatureRestrictionGrant.Matches(grant.Card.OracleText))
            {
                if ((grant != target || !match.Groups["other"].Success)
                    && !AllowsInteraction(origin, match.Groups["keywords"].Value
                        .Replace(" and shroud", ", shroud", StringComparison.OrdinalIgnoreCase)
                        .Replace(" and protection from ", ", protection from ", StringComparison.OrdinalIgnoreCase), opposing: false))
                {
                    return false;
                }
            }
        }
        return true;
    }

    private static bool CanTarget(AbilitySource source, Permanent target, bool opposing)
    {
        if (target.HasEquipmentShroud)
        {
            return false;
        }
        return AllowsInteraction(source, target.Card.OracleText, opposing);
    }

    private static bool AllowsInteraction(AbilitySource source, string text, bool opposing)
    {
        foreach (Match restriction in CounterTargetRestriction.Matches(text))
        {
            // Untargeted damage ignores shroud, hexproof and other targeting restrictions.
            if (source.SpellDamage && !restriction.Groups["protection"].Success)
            {
                continue;
            }
            if (!opposing && restriction.Groups["hexproof"].Success)
            {
                continue;
            }
            if (restriction.Groups["nongreen"].Success)
            {
                if ((SourceColors(source) & ManaColor.Green) == 0)
                {
                    return false;
                }
                continue;
            }
            if (!restriction.Groups["quality"].Success)
            {
                return false;
            }

            foreach (Capture part in restriction.Groups["quality"].Captures)
            {
                foreach (string quality in part.Value.ToLowerInvariant().Split(" and from ", StringSplitOptions.TrimEntries))
                {
                    if (ProtectedFrom(source, quality))
                    {
                        return false;
                    }
                }
            }
        }
        return true;
    }

    private static ManaColor SourceColors(AbilitySource source) => source.Card.PermanentColors | source.Card.CreatureColors;

    // Hexproof permits the controller's own ability. Unrecognized protection clauses remain conservative.
    private static bool ProtectedFrom(AbilitySource source, string quality)
    {
        const string ManaValue = "mana value ";
        const string OrGreater = " or greater";
        var colors = SourceColors(source);
        return quality switch
        {
            "white" => (colors & ManaColor.White) != 0,
            "blue" => (colors & ManaColor.Blue) != 0,
            "black" => (colors & ManaColor.Black) != 0,
            "red" => (colors & ManaColor.Red) != 0,
            "green" => (colors & ManaColor.Green) != 0,
            "colorless" => colors == ManaColor.None,
            "all colors" or "each color" => colors != ManaColor.None,
            "monocolored" => System.Numerics.BitOperations.PopCount((uint)colors) == 1,
            "multicolored" => System.Numerics.BitOperations.PopCount((uint)colors) > 1,
            "everything" => true,
            "spells" => source.SpellDamage,
            "colored" or "spells that are one or more colors" when source.SpellDamage => colors != ManaColor.None,
            "enchantments" when source.SpellDamage => source.Card.Types.HasFlag(CardType.Enchantment),
            "instants" or "instant spells" when source.SpellDamage => source.Card.Types.HasFlag(CardType.Instant),
            "sorceries" or "sorcery spells" when source.SpellDamage => source.Card.Types.HasFlag(CardType.Sorcery),
            _ when quality.EndsWith(" spells", StringComparison.Ordinal) =>
                source.SpellDamage && ProtectedFrom(source, quality[..^7]),
            "creatures" => source.Creature,
            "artifacts" => source.Artifact,
            "lands" => source.Card.IsLand,
            "legendary creatures" => source.Creature && source.Card.IsLegendary,
            _ when quality.Length > ManaValue.Length + OrGreater.Length && quality.StartsWith(ManaValue, StringComparison.Ordinal)
                && quality.EndsWith(OrGreater, StringComparison.Ordinal)
                && int.TryParse(quality.AsSpan(ManaValue.Length..^OrGreater.Length), out int minimum) => source.Card.ManaValue >= minimum,
            _ when quality.EndsWith('s') && !quality.Contains(' ') && source.Card.CreatureSubtypes.Count > 0 =>
                source.Card.CreatureSubtypes.Any(subtype => MatchesPlural(subtype, quality)),
            // Unknown qualities still block targeting, but cannot establish damage prevention.
            _ => !source.SpellDamage,
        };
    }

    private static bool MatchesPlural(string subtype, string plural)
    {
        const StringComparison Comparison = StringComparison.OrdinalIgnoreCase;
        return (subtype + "s").Equals(plural, Comparison) || (subtype + "es").Equals(plural, Comparison)
            || (subtype.EndsWith("f", Comparison) && (subtype[..^1] + "ves").Equals(plural, Comparison))
            || (subtype.EndsWith("y", Comparison) && (subtype[..^1] + "ies").Equals(plural, Comparison));
    }
}
