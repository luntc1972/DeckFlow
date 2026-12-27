using System.Text.RegularExpressions;
using DeckFlow.Core.Analysis;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.CutLab;

/// <summary>Recognizes payoff wordings specific to Cut Lab's role assignment.</summary>
internal static partial class CutLabPayoffText
{
    private const RegexOptions OracleRegexOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string NonTeamSubject = @"(?:commanders?|target)";
    private const string Player = @"(?:an?|each|target) (?:opponent|player)";
    private const string TriggerPlayer = Player + @"|each other opponent|the chosen player";
    private const string DamageRecipient = @"damage to (?:" + Player + @"|any target)\b";
    private const string LargeAmount = @"[1-9][0-9]+";
    private const string NamedGroup = @"(?:all )?(?:other )?(?!" + NonTeamSubject + @"\b)[\w'-]+ you control";
    private const string CreatureType = @"(?:(?!" + NonTeamSubject + @"\b)[\w'-]+ )?";
    private const string Group = @"(?:(?:all )?(?:other )?" + CreatureType + @"creatures|each (?:other )?" + CreatureType + @"creature)";
    private const string Pump = @" gets? \+";
    private const string ScalingPump = Pump + @"(?:[0-9]+|X)/\+(?:[0-9]+|X)[^.,;:]*\bfor each\b";

    /// <summary>Checks whether the front face supplies a Cut Lab payoff based on its rules text.</summary>
    internal static bool IsPayoff(string typeLine, string frontOracleText, string name)
    {
        if (CardTypeLine.PrimaryType(typeLine) == "Land"
            || CardTypeLine.FrontFace(typeLine).Contains("— Aura", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string oracle = OracleText.StripReminderText(WithoutGrantedAbilities(FrontFace(frontOracleText)));
        bool legendary = CardTypeLine.FrontFace(typeLine).StartsWith("Legendary ", StringComparison.OrdinalIgnoreCase);
        bool permanent = !CardTypeLine.IsNonPermanentFront(typeLine);
        if (!permanent && (ExtraCombatPattern().IsMatch(oracle) || DealsBigDamageToOpponents(oracle)))
        {
            return true;
        }

        string[] lines = oracle.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < lines.Length; i++)
        {
            string ability = StationPrefixPattern().Replace(lines[i], "");
            if (permanent && LoyaltyCostPattern().IsMatch(ability))
            {
                while (i + 1 < lines.Length && lines[i + 1].StartsWith("• ", StringComparison.Ordinal))
                {
                    i++;
                }

                continue;
            }

            while (i + 1 < lines.Length && lines[i + 1].StartsWith("• ", StringComparison.Ordinal))
            {
                string bullet = lines[++i];
                if (permanent && HasPayoffAbility(bullet[2..], name, legendary))
                {
                    return true;
                }

                ability += " " + bullet;
            }

            if (TeamPumpPattern().IsMatch(ability) || (permanent && HasPayoffAbility(ability, name, legendary)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool DealsBigDamageToOpponents(string oracle)
    {
        bool choseOpponentReachableTarget = false;
        foreach (string clause in oracle.Split(['.', ';', '\r', '\n', '•'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            Match choice = SpellDamageChoicePattern().Match(clause);
            foreach (Match damage in SpellDamagePattern().Matches(clause))
            {
                if (damage.Groups["them"].Success && !choseOpponentReachableTarget
                    && !(choice.Success && choice.Index < damage.Index))
                {
                    continue;
                }

                if (damage.Groups["big"].Success || damage.Groups["equal"].Success
                    || damage.Groups["per"].Success)
                {
                    return true;
                }
            }

            choseOpponentReachableTarget = choice.Success;
        }

        return false;
    }

    internal static bool HasSharedPayoff(string typeLine, string oracle, IReadOnlyList<string> categories, ManabaseMode mode, bool payoffMerit)
    {
        string front = FrontFace(oracle);
        string payoffOracle = SharedSpellPayoffOracle(front);
        return PlanRoleClassifier.FromCategories(categories, mode).HasFlag(PlanRole.Payoff)
            || HasSharedSpellFinisherEvidence(payoffOracle)
            || (payoffMerit && payoffOracle == front
                && (front == oracle || DeckStatClassifier.IsClosingPowerCard(typeLine, front)));
    }

    private static bool HasSharedSpellFinisherEvidence(string spell)
        => SpellFinisherPattern().IsMatch(spell)
            || TeamDoubleStrikePattern().IsMatch(spell)
            || DeckStatClassifier.IsStormFinisher(spell);

    private static string SharedSpellPayoffOracle(string frontOracleText)
    {
        string spell = OracleText.StripReminderText(WithoutGrantedAbilities(frontOracleText));
        return TeamDoubleStrikePattern().IsMatch(spell) ? spell : DoubleStrikePattern().Replace(spell, " ");
    }

    private static string FrontFace(string oracle)
    {
        int backFace = oracle.IndexOf("//", StringComparison.Ordinal);
        return backFace < 0 ? oracle : oracle[..backFace];
    }

    private static string WithoutGrantedAbilities(string oracle)
        => QuotedAbilityPattern().Replace(oracle, " ");

    private static bool HasPayoffAbility(string ability, string name, bool legendary)
    {
        Match trigger = TriggerPattern().Match(ability);
        if (!trigger.Success)
        {
            int colon = ability.IndexOf(':');
            if (colon <= 0)
            {
                return false;
            }

            string cost = ability[..colon];
            return LargeActivationPattern().IsMatch(ability, colon + 1)
                || (TeamCounterPattern().IsMatch(ability, colon + 1)
                    && !cost.StartsWith("Exhaust — ", StringComparison.OrdinalIgnoreCase)
                    && !SpendsSelf(cost, name, legendary));
        }

        int eventStart = trigger.Length;
        string cardName = SelfNameAtStart(ability.AsSpan(eventStart), name, legendary);
        Match teamAttack = TeamAttackEventPattern().Match(ability[eventStart..]);
        int comma = ability.IndexOf(',', eventStart + Math.Max(cardName.Length, teamAttack.Length));
        if (comma < 0)
        {
            return false;
        }

        string cause = ability[eventStart..comma];
        string effect = ability[(comma + 1)..].TrimStart();
        string kind = trigger.Groups["kind"].Value;
        return (!kind.Equals("when", StringComparison.OrdinalIgnoreCase) && TeamCounterPattern().IsMatch(effect))
            || HasScalingAttackPump(cause, effect)
            || HasDamageTrigger(kind, cause, effect, cardName);
    }

    private static bool SpendsSelf(string cost, string name, bool legendary)
    {
        foreach (Match action in SpendCostPattern().Matches(cost))
        {
            ReadOnlySpan<char> subject = cost.AsSpan(action.Index + action.Length);
            if (SelfCostSubjectPattern().IsMatch(subject) || SelfNameAtStart(subject, name, legendary).Length > 0)
            {
                return true;
            }
        }

        return false;
    }

    private static string SelfNameAtStart(ReadOnlySpan<char> cause, string name, bool legendary)
    {
        if (StartsWithName(cause, name))
        {
            return name;
        }

        // Legendary card text can use the name before the comma as a self-reference.
        int comma = name.IndexOf(',');
        if (comma > 0 && StartsWithName(cause, name[..comma]))
        {
            return name[..comma];
        }

        if (legendary)
        {
            string withoutArticle = name.StartsWith("The ", StringComparison.OrdinalIgnoreCase) ? name[4..]
                : name.StartsWith("An ", StringComparison.OrdinalIgnoreCase) ? name[3..]
                : name.StartsWith("A ", StringComparison.OrdinalIgnoreCase) ? name[2..]
                : name;
            int space = withoutArticle.IndexOf(' ');
            string firstWord = space < 0 ? withoutArticle : withoutArticle[..space];
            if (StartsWithName(cause, firstWord))
            {
                return firstWord;
            }
        }

        return string.Empty;
    }

    private static bool StartsWithName(ReadOnlySpan<char> text, string name)
        => name.Length > 0 && text.StartsWith(name, StringComparison.OrdinalIgnoreCase)
            && (text.Length == name.Length || text[name.Length] is ' ' or ',');

    private static bool HasDamageTrigger(string kind, string cause, string effect, string cardName)
    {
        if ((kind.Equals("when", StringComparison.OrdinalIgnoreCase) && !JoinedWheneverPattern().IsMatch(cause))
            || (!TriggerDamagePattern().IsMatch(effect) && !HasOpponentDamage(cause, effect)))
        {
            return false;
        }

        string subject = cardName.Length == 0 ? cause : "this permanent" + cause[cardName.Length..];
        return !SelfEventPattern().IsMatch(subject) || JoinedEventPattern().IsMatch(subject);
    }

    private static bool HasOpponentDamage(string cause, string effect)
    {
        if (TeamAttackEventPattern().IsMatch(cause) && AttackedRecipientDamageOrLifeLossPattern().IsMatch(effect))
        {
            return true;
        }

        bool opponentInEvent = OpponentPattern().IsMatch(cause);
        bool attacksYou = AttacksYouPattern().IsMatch(cause);
        foreach (Match match in ReferredDamagePattern().Matches(effect))
        {
            if (opponentInEvent || OpponentPattern().IsMatch(effect.AsSpan(0, match.Index))
                || (attacksYou && match.Groups["controller"].Success))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasScalingAttackPump(string cause, string effect)
        => AttackingTeamPumpPattern().IsMatch(effect)
            || (TeamAttackEventPattern().IsMatch(cause) && AttackerPumpPattern().IsMatch(effect));

    [GeneratedRegex(@"""[^""]*""|“[^”]*”", OracleRegexOptions)]
    private static partial Regex QuotedAbilityPattern();

    [GeneratedRegex(@"double strike", OracleRegexOptions)]
    private static partial Regex DoubleStrikePattern();

    [GeneratedRegex(@"(?:" + EffectStart + @"|— )(?:your creatures|" + ControlledGroup
        + @")(?: gets? [+-][0-9X]+/[+-][0-9X]+ and)? gains? (?:[\w, -]{1,60} and )?double strike\b", OracleRegexOptions)]
    private static partial Regex TeamDoubleStrikePattern();

    [GeneratedRegex(@"\badditional combat phase\b", OracleRegexOptions)]
    private static partial Regex ExtraCombatPattern();

    private const string SpellDamageTarget = @"(?:any (?:other )?target|any number of targets|each of X targets|(?:each of )?up to (?:[0-9]+|[a-z]{1,12}) targets"
        + @"|(?:an? |target |each (?:other )?)(?:player(?: or planeswalker)?|opponent)|that (?:permanent or )?player)\b";

    [GeneratedRegex(@"\bchooses? " + SpellDamageTarget, OracleRegexOptions)]
    private static partial Regex SpellDamageChoicePattern();

    [GeneratedRegex(@"\bdeals? (?:(?:(?<big>(?:(?:twice|[a-z]{1,12} times) )?X|that much|[89]|[1-9][0-9]+)|[0-7]) )?damage "
        + @"(?:(?<equal>equal to) [^,.]{1,160}? to |(?<per>for each [^,.]{1,100}?) to |divided [^.;]{1,80}? among |to )"
        + @"(?:each (?:other )?(?:[\w'-]{1,30} )?(?:creature|planeswalker|battle)\b[^,.]{0,60}?(?:, (?:and )?| and )){0,3}"
        + @"(?:" + SpellDamageTarget + @"|(?:each of )?(?<them>them)\b)"
        + @"(?:(?<equal> equal to)\b|(?<per>(?: and each creature they control)? for each)\b)?", OracleRegexOptions)]
    private static partial Regex SpellDamagePattern();

    [GeneratedRegex(@"\beach (?:other )?opponent loses? (?:life equal to\b|(?:[0-9]{1,10}|X|that much|half their) life\b)"
        + @"|\b(?:target (?:opponent|player)|an opponent) loses? (?:life equal to\b"
        + @"|(?:X|that much|half their|[89]|[1-9][0-9]{1,9}) life\b|[0-9]{1,10} life for each\b)"
        + @"|\b(?:you (?:may )?take|target player takes) an extra turn\b"
        + @"|(?:^|[.\n,] *|• |— )take an extra turn\b", OracleRegexOptions)]
    private static partial Regex SpellFinisherPattern();

    [GeneratedRegex(@"^[0-9]{1,10}\+ \| ", OracleRegexOptions)]
    private static partial Regex StationPrefixPattern();

    [GeneratedRegex(@"^(?:[^.:•—]+ — )?(?<kind>whenever|when|at the beginning of) ", OracleRegexOptions)]
    private static partial Regex TriggerPattern();

    [GeneratedRegex(@"\b(?:and|or) whenever\b", OracleRegexOptions)]
    private static partial Regex JoinedWheneverPattern();

    [GeneratedRegex(@"^(?:this(?: (?:artifact|card|creature|enchantment|equipment|permanent|planeswalker|token|vehicle))?|(?:the )?(?:equipped|enchanted) creature) (?:enters|attacks|blocks|dies|deals (?:combat )?damage)\b", OracleRegexOptions)]
    private static partial Regex SelfEventPattern();

    [GeneratedRegex(@"\b(?:and|or) (?:at the beginning of\b|(?:when(?:ever)? )?(?:a|an|another|each|one or more|you|your)\b[^,]{0,80}\b(?:enters?|attacks?|blocks?|dies|die|deals?|casts?|draws?|sacrifices?|taps?)\b)", OracleRegexOptions)]
    private static partial Regex JoinedEventPattern();

    [GeneratedRegex(@"\b(?:deals? (?:(?:[0-9]+|X|that much) )?damage (?:equal to [^,;:]{1,120} )?to (?:"
        + TriggerPlayer + @"|any target)\b|(?:" + TriggerPlayer
        + @") loses? (?:(?:[0-9]+|X|that much|half their) life\b|life equal to\b))", OracleRegexOptions)]
    private static partial Regex TriggerDamagePattern();

    private const string ControllerRecipient = @"(?:its|that (?:creature|permanent|spell)['’]s) controller";
    private const string ReferredRecipient = @"(?:that (?:player|opponent)|them|(?<controller>" + ControllerRecipient + @"))";

    [GeneratedRegex(@"^(?:a|another) (?:[\w'-]+ )?creature(?: with [^,]{1,80})? attacks you\b", OracleRegexOptions)]
    private static partial Regex AttacksYouPattern();

    [GeneratedRegex(@"\bdeals? (?:[0-9]+|X|that much) damage to (?:(?:the )?defending player|the player or planeswalker (?:it['’]s|that creature is) attacking)\b"
        + @"|\b(?:the )?defending player loses? (?:[0-9]{1,10}|X|that much) life\b", OracleRegexOptions)]
    private static partial Regex AttackedRecipientDamageOrLifeLossPattern();

    [GeneratedRegex(@"\bopponents?\b", OracleRegexOptions)]
    private static partial Regex OpponentPattern();

    [GeneratedRegex(@"\b(?:deals? (?:(?:[0-9]+|X|that much) )?damage (?:equal to [^,;:•]{1,120} )?to "
        + ReferredRecipient + @"\b|(?:" + ReferredRecipient + @"|they) loses? (?:(?:[0-9]+|X|that much|half their) life\b|life equal to\b))", OracleRegexOptions)]
    private static partial Regex ReferredDamagePattern();

    [GeneratedRegex(@"\b(?:deals? " + LargeAmount + " " + DamageRecipient
        + @"|(?:an|each|target) opponent loses? " + LargeAmount + @" life\b)", OracleRegexOptions)]
    private static partial Regex LargeActivationPattern();

    [GeneratedRegex(@"^(?:[+−-](?:[0-9]{1,10}|X)|0):", OracleRegexOptions)]
    private static partial Regex LoyaltyCostPattern();

    [GeneratedRegex(@"\b(?:sacrifice|exile) ", OracleRegexOptions)]
    private static partial Regex SpendCostPattern();

    [GeneratedRegex(@"^(?:this|it)\b", OracleRegexOptions)]
    private static partial Regex SelfCostSubjectPattern();

    private const string ControlledGroup = @"(?:" + Group + @"|(?:all )?(?:other )?creature tokens) you control(?: of the chosen type)?|" + NamedGroup;
    private const string EffectStart = @"(?:^|[.,;:] *|• |\band )(?:then )?";

    // Keep the first item open to new keywords, stopping at clause verbs and list separators.
    // Require whole known abilities after separators so the grant cannot absorb a second subject's effect.
    private const string GrantedAbilityWord = @"(?!(?:and|gains?|has|have|gets?)\b)[\w-]+";
    private const string GrantedAbility = GrantedAbilityWord + "(?: " + GrantedAbilityWord + "){0,4}";
    private const string KnownGrantedAbility = @"(?:flying|first strike|double strike|deathtouch|haste|hexproof(?: from [\w-]+)?|indestructible|lifelink|menace|reach|trample|vigilance|shroud|fear|intimidate|shadow|horsemanship|skulk|prowess|infect|wither|ward \{[0-9]+\}|toxic [0-9]+|protection from [\w-]+)";
    private const string TeamAbilityGrant = @"(?: (?:gains?|has|have) " + GrantedAbility
        + @"(?:(?:, (?:and )?| and )" + KnownGrantedAbility + "){0,7},? and)?";

    [GeneratedRegex(@"(?:" + EffectStart + @"|— (?:then )?)(?:(?:" + ControlledGroup + ")" + TeamAbilityGrant + Pump + @"(?:[2-9]|" + LargeAmount
        + @"|X)/\+(?:[0-9]+|X)\b|(?:" + ControlledGroup + "|" + Group + ")" + TeamAbilityGrant + Pump
        + @"[1-9][0-9]*/[+-][0-9]+\b[^.,;:]*\bfor each\b)", OracleRegexOptions)]
    private static partial Regex TeamPumpPattern();

    private const string CounterQuantity = @"(?:a|[1-9][0-9]*|X|that many|a number of|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty)";

    [GeneratedRegex(@"\bput " + CounterQuantity + @" \+1/\+1 counters? on each (?:other )?(?!" + NonTeamSubject
        + @"\b)(?:[\w'-]+ you control\b|[\w'-]+ creature\b|creature of (?:the )?(?:chosen|that) type\b)", OracleRegexOptions)]
    private static partial Regex TeamCounterPattern();

    [GeneratedRegex(@"^(?:a|an|another) (?:(?:[\w'-]{1,30} )?creature|[\w'-]{1,30}(?:(?:, (?:or )?| or )[\w'-]{1,30}){0,8})"
        + @" you control(?: with [^,]{1,80})? attacks\b", OracleRegexOptions)]
    private static partial Regex TeamAttackEventPattern();

    [GeneratedRegex(EffectStart + @"(?:it|that creature)" + ScalingPump, OracleRegexOptions)]
    private static partial Regex AttackerPumpPattern();

    [GeneratedRegex(EffectStart + @"(?:each attacking creature|attacking creatures) you control" + ScalingPump, OracleRegexOptions)]
    private static partial Regex AttackingTeamPumpPattern();
}
