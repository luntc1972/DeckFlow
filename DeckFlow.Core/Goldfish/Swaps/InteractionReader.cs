using System.Text.RegularExpressions;
using DeckFlow.Core.Analysis;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Reads interaction jobs and target coverage from Oracle text and Cut Lab roles.</summary>
public static partial class InteractionReader
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const InteractionTarget Nonland = InteractionTarget.Creature | InteractionTarget.Artifact
        | InteractionTarget.Enchantment | InteractionTarget.Planeswalker;
    private const string Count = @"(?:(?:up to )?(?:one|two|three|four|five|X) |any number of )?";
    private const string Scope = Count + @"(?:(?:other|another) )?(?<scope>target |all |each |every )(?:other )?";
    private const string TargetWord = @"(?!(?:you|they|to|from|in|on|with|without|until|if|unless|gets?|gains?|deals?|is|are|that|then|and target|or target)\b)[\w/'’+-]+";
    private const string Target = @"(?<target>" + TargetWord + @"(?:(?: |, )" + TargetWord + @")*)";

    private const string TuckDestination = @"(?:into |on (?:(?:their choice of )?the )?(?:top(?: or bottom)?|bottom) of )[^,.;]*\blibrary\b";

    /// <summary>Returns the card's interaction profile, or null when no interaction is identified.</summary>
    public static InteractionCard? Read(DeckCardEntry entry, IReadOnlyList<string> roles) =>
        Read(entry, roles, null);

    /// <summary>Reads the card while using the owner's jobs and targets when supplied.</summary>
    public static InteractionCard? Read(DeckCardEntry entry, IReadOnlyList<string> roles,
        (InteractionJob Jobs, InteractionTarget Hits)? ownerCorrection)
    {
        CardFact fact = ScryfallCardFactMapper.ToCardFact(entry.Card, entry.Quantity, entry.IsCommander);
        InteractionJob jobs = roles.Contains(CutLabRoleKeys.Protection) ? InteractionJob.ProtectOwn : InteractionJob.None;
        InteractionTarget hits = InteractionTarget.None;
        bool reusable = false;
        bool canBeFree = false;
        bool instantSpeed = fact.IsInstantSpeed;
        double? landAbilityManaValue = null;
        bool overload = false;
        bool unlimitedCounter = false;
        var counterLimits = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        IReadOnlyList<ScryfallFaceData> faces = entry.Card.CardFaces is { Count: > 0 } cardFaces
            ? cardFaces
            : [new() { TypeLine = fact.TypeLine, OracleText = fact.FrontOracleText, ManaCost = entry.Card.ManaCost }];

        foreach (var face in faces)
        {
            string oracle = OracleText.StripReminderText(face.OracleText ?? string.Empty);
            bool isLand = CardTypeLine.PrimaryType(face.TypeLine) == "Land";
            bool isPermanent = !CardTypeLine.IsNonPermanentFront(face.TypeLine);
            canBeFree |= (!isLand && face.ManaCost == "{0}") || FreeCastPattern().IsMatch(oracle);

            Match aura = DisablingAuraPattern().Match(oracle);
            if (aura.Success && face.TypeLine?.Contains("Aura", StringComparison.OrdinalIgnoreCase) == true
                && !aura.Groups["target"].Value.Contains("you control", StringComparison.OrdinalIgnoreCase))
            {
                InteractionTarget auraTargets = ReadPermanentTypes(aura.Groups["target"].Value);
                if (auraTargets != InteractionTarget.None)
                {
                    jobs |= InteractionJob.RemoveOne;
                    hits |= auraTargets;
                }
            }

            foreach (string rawClause in InteractionClauseSeparator().Split(oracle))
            {
                string clause = StationPrefixPattern().Replace(rawClause.Trim(), string.Empty);
                overload |= clause.StartsWith("Overload ", StringComparison.OrdinalIgnoreCase);
                bool interacts = (jobs & InteractionJob.ProtectOwn) != 0
                    && DeckStatClassifier.IsProtectionCard(string.Empty, clause);
                foreach (Match counter in CounterPattern().Matches(clause))
                {
                    jobs |= InteractionJob.StopSpell;
                    hits |= InteractionTarget.Spell;
                    interacts = true;
                    string limit = string.Join(" ", new[] { counter.Groups["before"].Value, counter.Groups["after"].Value }
                        .Where(part => part.Length > 0));
                    if (limit.Length == 0)
                        unlimitedCounter = true;
                    else
                        counterLimits.Add(limit);
                }

                foreach (Match effect in RemovalPattern().Matches(clause))
                {
                    InteractionTarget affected = ReadTargets(effect, clause);
                    if (affected == InteractionTarget.None)
                    {
                        continue;
                    }

                    hits |= affected;
                    if (affected == InteractionTarget.Spell)
                    {
                        jobs |= InteractionJob.StopSpell;
                        interacts = true;
                        continue;
                    }

                    string scope = effect.Groups["scope"].Value;
                    jobs |= scope.Equals("target ", StringComparison.OrdinalIgnoreCase)
                        || effect.Groups["target"].Value.Equals("any target", StringComparison.OrdinalIgnoreCase)
                        ? InteractionJob.RemoveOne
                        : InteractionJob.ClearBoard;
                    interacts = true;
                }

                if (!interacts || !isPermanent)
                {
                    continue;
                }

                Match activation = ActivatedAbilityPattern().Match(clause);
                if (activation.Success)
                {
                    instantSpeed |= !LoyaltyCostPattern().IsMatch(activation.Groups["cost"].Value.Trim())
                        && !clause.Contains("only as a sorcery", StringComparison.OrdinalIgnoreCase);
                    if (isLand)
                    {
                        double cost = ManaCostParser.Parse(activation.Groups["cost"].Value).ManaValue;
                        landAbilityManaValue = Math.Min(landAbilityManaValue ?? cost, cost);
                    }
                }

                reusable |= (activation.Success || RepeatableTriggerPattern().IsMatch(clause))
                    && !HasSingleUseCost(clause, face.Name ?? fact.Name);
            }
        }

        if ((hits & (Nonland | InteractionTarget.Land)) != 0
            && (overload || roles.Contains(CutLabRoleKeys.InteractionMass)))
        {
            jobs |= InteractionJob.ClearBoard;
        }

        if (ownerCorrection is { } correction)
        {
            (jobs, hits) = correction;
        }

        return jobs == InteractionJob.None ? null
            : new InteractionCard(fact.Name, jobs, hits, landAbilityManaValue ?? fact.ManaValue, canBeFree, instantSpeed, reusable,
                ownerCorrection.HasValue)
            {
                CounterLimit = ownerCorrection.HasValue || unlimitedCounter || counterLimits.Count == 0
                    ? null
                    : string.Join("\n", counterLimits),
            };
    }

    /// <summary>Checks whether the replacement preserves every job, target, and interaction advantage.</summary>
    public static bool Covers(InteractionCard replacement, InteractionCard original) =>
        (replacement.Jobs & original.Jobs) == original.Jobs
        && (replacement.Hits & original.Hits) == original.Hits
        && (replacement.CounterLimit is null || !original.Jobs.HasFlag(InteractionJob.StopSpell)
            || string.Equals(replacement.CounterLimit, original.CounterLimit, StringComparison.OrdinalIgnoreCase))
        && replacement.ManaValue <= original.ManaValue
        && (!original.CanBeFree || replacement.CanBeFree)
        && (!original.InstantSpeed || replacement.InstantSpeed)
        && (!original.Reusable || replacement.Reusable);

    /// <summary>Checks whether the interaction costs its own source and cannot repeat.</summary>
    private static bool HasSingleUseCost(string clause, string name)
    {
        int separator = clause.IndexOf(':');
        if (separator < 0)
        {
            return false;
        }

        ReadOnlySpan<char> cost = clause.AsSpan(0, separator);
        return SingleUseCostPattern().IsMatch(clause)
            || cost.Contains("sacrifice " + name, StringComparison.OrdinalIgnoreCase)
            || cost.Contains("exile " + name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Reads the target clauses for supported spells and abilities.</summary>
    private static InteractionTarget ReadTargets(Match effect, string clause)
    {
        string target = effect.Groups["target"].Value;
        string suffix = clause[(effect.Index + effect.Length)..];
        if (ExcludedTargetPattern().IsMatch(suffix)
            || OwnedShrinkTargetPattern().IsMatch(effect.Value)
            || (effect.Groups["bounce"].Success && !BounceDestinationPattern().IsMatch(suffix)))
        {
            return InteractionTarget.None;
        }

        if (target.Equals("any target", StringComparison.OrdinalIgnoreCase))
        {
            return InteractionTarget.Creature | InteractionTarget.Planeswalker;
        }

        if (SpellTargetPattern().IsMatch(target))
        {
            return InteractionTarget.Spell;
        }

        return ReadPermanentTypes(target);
    }

    /// <summary>Maps target wording to the permanent types it can affect.</summary>
    private static InteractionTarget ReadPermanentTypes(string target)
    {
        InteractionTarget hits = InteractionTarget.None;
        InteractionTarget excluded = InteractionTarget.None;
        bool includesPermanents = false;
        foreach (Match word in PermanentTypePattern().Matches(target))
        {
            string type = word.Groups["type"].Value.ToLowerInvariant().TrimEnd('s');
            includesPermanents |= type == "permanent";
            var flag = type switch
            {
                "creature" => InteractionTarget.Creature,
                "artifact" => InteractionTarget.Artifact,
                "enchantment" => InteractionTarget.Enchantment,
                "planeswalker" => InteractionTarget.Planeswalker,
                "land" => InteractionTarget.Land,
                _ => InteractionTarget.None
            };
            if (word.Groups["non"].Success)
                excluded |= flag;
            else
                hits |= flag;
        }

        return includesPermanents ? hits | ((Nonland | InteractionTarget.Land) & ~excluded) : hits;
    }

    /// <summary>Matches language that counters a spell or ability.</summary>
    [GeneratedRegex(@"\bcounter " + Count + @"(?:target (?:(?<before>(?:(?!\b(?:unless|if)\b)[^.;:\n])+?) )?spells?\b(?: (?<after>(?:with|without|that|from|cast|unless|if)\b[^.;:\n]*?)(?=,|$|[.;:\n]))?|that spell\b)", Options)]
    private static partial Regex CounterPattern();

    // Bound target descriptions to the affected objects so a later effect cannot lend its types.
    /// <summary>Matches supported permanent-removal instructions.</summary>
    [GeneratedRegex(@"\b(?:(?:destroy|exile|gain control of|(?<bounce>return)) " + Scope + Target
        + @"|the owner of " + Scope + Target + @"(?= shuffles it " + TuckDestination + @")"
        + @"|put " + Scope + Target + @"(?= " + TuckDestination + @")"
        + @"|choose " + Scope + Target + @"(?=\. Its owner puts it " + TuckDestination + @")"
        + @"|deals? [^,:;]*?\bdamage(?: equal to [^,:;]+?)? (?:to |divided as you choose among )(?:" + Scope + Target + @"|(?<target>any target)\b)"
        + @"|" + Scope + Target + @"(?: an opponent controls| you control| you don't control)? gets? [-−][\dx]+/[-−][\dx]+)", Options)]
    private static partial Regex RemovalPattern();

    /// <summary>Matches target restrictions that exclude a subset of objects.</summary>
    [GeneratedRegex(@"^ (?:(?:you (?:control|own)\b)|(?:from|in) (?:[^,;]*? )?(?:graveyards?|hands?|libraries|exile)\b)", Options)]
    private static partial Regex ExcludedTargetPattern();

    /// <summary>Matches shrink effects whose targets are limited by control.</summary>
    [GeneratedRegex(@" you control gets? ", Options)]
    private static partial Regex OwnedShrinkTargetPattern();

    /// <summary>Matches a return instruction that sends the target to hand.</summary>
    [GeneratedRegex(@"\bto [^,;]*(?:hands?|librar(?:y|ies))\b", Options)]
    private static partial Regex BounceDestinationPattern();

    /// <summary>Matches the permitted target on the stack.</summary>
    [GeneratedRegex(@"\bspells?$", Options)]
    private static partial Regex SpellTargetPattern();

    /// <summary>Matches the permanent types named in a target clause.</summary>
    [GeneratedRegex(@"\b(?<non>non)?(?<type>permanents?|creatures?|artifacts?|enchantments?|planeswalkers?|lands?)\b", Options)]
    private static partial Regex PermanentTypePattern();

    /// <summary>Matches wording that allows an interaction to be cast for free.</summary>
    [GeneratedRegex(@"\b(?:cast (?:this spell|this card|it) without paying its mana cost|you may (?:pay \{0\}|[^{.\n]*?) rather than pay (?:this spell's|its) mana cost)\b|^evoke[—–-]\s*exile [^\n]+ from your hand\b", Options | RegexOptions.Multiline)]
    private static partial Regex FreeCastPattern();

    // Keep the destination and activation restriction with the clauses that they qualify.
    /// <summary>Matches boundaries between independently interpreted interaction clauses.</summary>
    [GeneratedRegex(@"\.(?! (?:Its owner puts it |Activate [^.\n]*only as a sorcery\b))|[\n•]", Options)]
    private static partial Regex InteractionClauseSeparator();

    /// <summary>Matches the charge threshold prefix on a Spacecraft line.</summary>
    [GeneratedRegex(@"^\d+\+\s*\|\s*", Options)]
    private static partial Regex StationPrefixPattern();

    /// <summary>Matches a cost followed by an activated instruction.</summary>
    [GeneratedRegex(@"^(?!(?:when|whenever|at)\b)(?<cost>[^:]+):", Options)]
    private static partial Regex ActivatedAbilityPattern();

    /// <summary>Matches the loyalty counter cost of a planeswalker ability.</summary>
    [GeneratedRegex(@"^(?:[+−-][0-9]+|0|X)$", Options)]
    private static partial Regex LoyaltyCostPattern();

    /// <summary>Matches wording that identifies a repeatable triggered ability.</summary>
    [GeneratedRegex(@"^(?:at the beginning|whenever)\b", Options)]
    private static partial Regex RepeatableTriggerPattern();

    /// <summary>Matches Aura text that disables or restricts the enchanted permanent.</summary>
    [GeneratedRegex(@"^enchant (?<target>[^.\r\n]+)\r?\n(?:(?!^enchant )[^\n]*\n)*?enchanted [^\n]*?(?:loses all (?:other )?(?:card types|types|abilities)|can['’]t (?:attack or block|block or attack))\b", Options | RegexOptions.Multiline)]
    private static partial Regex DisablingAuraPattern();

    /// <summary>Matches a payment that consumes the ability's own source.</summary>
    [GeneratedRegex(@"^[^:]*\b(?:discard this card|sacrifice this (?:creature|artifact|enchantment|permanent|land)|exile this (?:creature|artifact|enchantment|permanent|land))\b[^:]*:", Options)]
    private static partial Regex SingleUseCostPattern();
}
