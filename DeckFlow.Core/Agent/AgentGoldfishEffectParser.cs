using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Agent;

/// <summary>Parses the closed goldfish effect patterns from a card's front-face facts.</summary>
/// <remarks>
/// Parenthetical reminder text is ignored. Plains, Island, Swamp, Mountain, and Forest subtypes
/// imply their tap abilities. Explicit mana producers on lands, artifacts, and creatures match
/// <c>Add</c> with a fixed color-symbol sequence, a choice of two single symbols, or one mana of
/// any color, with an optional <c>{T}:</c> prefix. Instants and sorceries can add a fixed color-symbol
/// sequence as a ritual. Standalone draw clauses match <c>Draw a card</c>, <c>Draw one card</c>,
/// <c>Draw 1 card</c>, or <c>Draw N cards</c> for one through ten in words or a fixed integer in digits.
/// Tutors match <c>Search your library for a[n] [restriction] card</c>, optional revelation,
/// placement in hand or on the battlefield, and <c>then shuffle</c>. The supported restrictions
/// are basic land, land, creature, artifact, enchantment, instant, sorcery, instant or sorcery,
/// and any card. A battlefield tutor that specifies tapped placement is partially modeled.
/// Variable X, if, unless, instead, choose, for each, and a non-tap-only activation cost make
/// the entire card unmodeled.
/// The goldfish does not grant rituals whose text states a required additional cost to cast
/// (excluding optional <c>you may</c> costs), because it does not pay additional costs.
/// </remarks>
public static class AgentGoldfishEffectParser
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string ColorSymbol = @"\{[WUBRGC]\}";
    private const string ClauseEnd = @"(?=$|,)";

    private static readonly Regex AmbiguousText = new(@"\b(?:X|if|unless|instead|chooses?|for\s+each)\b", Options);
    private static readonly Regex RequiredAdditionalCost = new(
        @"(?:\A|[.\r\n;])\s*As an additional cost to cast this spell,(?!\s*you may\b)", Options);
    private static readonly Regex Whitespace = new(@"\s+");
    private static readonly Regex GuardedStatement = new(@"\A(?:when|whenever|at|you may)\b", Options);
    private static readonly Regex ThenContinuation = new(@",\s*then\s+", Options);
    private static readonly Regex LeadingContinuation = new(@"\A,\s*(?:then\s+)?", Options);
    private static readonly Regex ManaSymbol = new(@"(?<=\{)[WUBRGC](?=\})", Options);
    private static readonly Regex AddMana = new(
        @"\A(?<tap>\{T\}\s*:\s*)?Add (?:(?<any>one mana of any (?:one )?color)|(?<colors>(?:" +
        ColorSymbol + @")+)(?: or (?<alternative>" + ColorSymbol + @"))?)" + ClauseEnd, Options);
    private static readonly Regex Draw = new(
        @"\ADraw (?:(?:a|one|1) card|(?<count>one|two|three|four|five|six|seven|eight|nine|ten|[0-9]+) cards)" +
        ClauseEnd, Options);
    private static readonly Regex Tutor = new(
        @"\ASearch your library for an? (?:(?<restriction>basic land|land|creature|artifact|enchantment|" +
        @"instant or sorcery|instant|sorcery) )?card,\s*(?:reveal it(?:,\s*(?:and )?| and )|and )?" +
        @"put it (?:into your hand|(?<battlefield>onto the battlefield)(?<tapped> tapped)?),\s*" +
        @"then shuffle(?: your library)?" + ClauseEnd, Options);

    private static readonly (string Subtype, ManaColor Color)[] BasicLandColors =
    [
        ("Plains", ManaColor.White),
        ("Island", ManaColor.Blue),
        ("Swamp", ManaColor.Black),
        ("Mountain", ManaColor.Red),
        ("Forest", ManaColor.Green)
    ];

    private static readonly IReadOnlyList<IReadOnlyList<ManaColor>> AnyColorOptions =
        Array.AsReadOnly(BasicLandColors.Select(entry => SingleColor(entry.Color)).ToArray());

    /// <summary>Finds recognized effects and classifies coverage for the canonical card.</summary>
    public static AgentGoldfishParseResult Parse(AgentCardFacts facts)
    {
        AgentCardFaceFacts? front = facts.Faces?.FirstOrDefault();
        string? typeLine = front is null ? facts.TypeLine : front.TypeLine;
        string? manaCost = front is null ? facts.ManaCost : front.ManaCost;
        string text = StripReminderText((front is null ? facts.OracleText : front.OracleText) ?? "");
        ParsedManaCost cost = ManaCostParser.Parse(manaCost);
        string[] statements = text.Split(['.', '\r', '\n', ';'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (cost.HasVariableCost || AmbiguousText.IsMatch(text) || statements.Any(HasNonTapCost))
        {
            return new AgentGoldfishParseResult(facts.CardId, AgentGoldfishModelingStatus.Unmodeled, []);
        }

        string[] sections = (typeLine ?? "").Split(['—', '–'], 2, StringSplitOptions.TrimEntries);
        string[] types = sections[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        AgentGoldfishProducerKind? producerKind = GetProducerKind(types);
        int? ritualManaValue = manaCost is not null && (HasType(types, "Instant") || HasType(types, "Sorcery"))
            && !HasRequiredAdditionalCost(text)
            ? cost.ManaValue
            : null;
        var effects = new List<AgentGoldfishEffect>();
        if (producerKind == AgentGoldfishProducerKind.Land && sections.Length > 1)
        {
            string[] subtypes = sections[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            IReadOnlyList<ManaColor>[] options = BasicLandColors
                .Where(entry => HasType(subtypes, entry.Subtype))
                .Select(entry => SingleColor(entry.Color))
                .ToArray();
            if (options.Length > 0)
            {
                effects.Add(new AgentGoldfishManaProducer(AgentGoldfishProducerKind.Land, 1, Array.AsReadOnly(options)));
            }
        }

        bool hasResidual = false;
        foreach (string statement in statements)
        {
            hasResidual |= ParseStatement(Whitespace.Replace(statement, " "), producerKind, ritualManaValue, effects);
        }

        AgentGoldfishModelingStatus status = effects.Count == 0
            ? AgentGoldfishModelingStatus.Unmodeled
            : hasResidual ? AgentGoldfishModelingStatus.PartiallyModeled : AgentGoldfishModelingStatus.FullyModeled;
        return new AgentGoldfishParseResult(facts.CardId, status, effects.AsReadOnly());
    }

    // Why: The goldfish does not pay additional casting costs, so neither ritual path can grant this mana.
    /// <summary>Detects mandatory extra costs that prevent modeling a spell at its printed price.</summary>
    internal static bool HasRequiredAdditionalCost(string text) => RequiredAdditionalCost.IsMatch(text);

    /// <summary>Extracts supported effects from one rules statement.</summary>
    private static bool ParseStatement(
        string statement,
        AgentGoldfishProducerKind? producerKind,
        int? ritualManaValue,
        List<AgentGoldfishEffect> effects)
    {
        bool hasResidual = false;
        bool isActivated = statement.Contains(':');
        while (statement.Length > 0)
        {
            var (effect, length, hasModifier) = ParseClause(statement, producerKind, ritualManaValue);
            if (effect is null)
            {
                hasResidual = true;
                Match continuation = ThenContinuation.Match(statement);
                if (isActivated || !continuation.Success || GuardedStatement.IsMatch(statement))
                {
                    break;
                }

                statement = statement[(continuation.Index + continuation.Length)..];
                continue;
            }

            effects.Add(effect);
            hasResidual |= hasModifier;
            if (length == statement.Length)
            {
                break;
            }

            if (isActivated)
            {
                // Additional instructions belong to the same activation.
                return true;
            }

            statement = LeadingContinuation.Replace(statement[length..], "", 1);
            hasResidual |= statement.Length == 0;
        }

        return hasResidual;
    }

    /// <summary>Interprets a single clause within a rules statement.</summary>
    private static (AgentGoldfishEffect? Effect, int Length, bool HasModifier) ParseClause(
        string text, AgentGoldfishProducerKind? producerKind, int? ritualManaValue)
    {
        Match mana = AddMana.Match(text);
        if (mana.Success)
        {
            Group any = mana.Groups["any"];
            Group alternative = mana.Groups["alternative"];
            IReadOnlyList<ManaColor> colors = ReadColors(mana.Groups["colors"].Value);
            if (producerKind is { } kind)
            {
                if (any.Success)
                {
                    return (new AgentGoldfishManaProducer(kind, 1, AnyColorOptions), mana.Length, false);
                }

                if (!alternative.Success || colors.Count == 1)
                {
                    IReadOnlyList<IReadOnlyList<ManaColor>> options = alternative.Success
                        ? [colors, ReadColors(alternative.Value)]
                        : [colors];
                    return (new AgentGoldfishManaProducer(kind, colors.Count, options), mana.Length, false);
                }
            }
            else if (ritualManaValue is { } value && !mana.Groups["tap"].Success && !any.Success && !alternative.Success)
            {
                return (new AgentGoldfishRitual(colors.Count - value, colors), mana.Length, false);
            }
        }

        Match draw = Draw.Match(text);
        if (draw.Success && TryDrawCount(draw, out int count))
        {
            return (new AgentGoldfishDraw(count), draw.Length, false);
        }

        Match tutor = Tutor.Match(text);
        if (tutor.Success)
        {
            AgentGoldfishTutorDestination destination = tutor.Groups["battlefield"].Success
                ? AgentGoldfishTutorDestination.Battlefield
                : AgentGoldfishTutorDestination.Hand;
            return (new AgentGoldfishTutor(GetRestriction(tutor.Groups["restriction"].Value), destination),
                tutor.Length, tutor.Groups["tapped"].Success);
        }

        return default;
    }

    /// <summary>Checks for an activation cost beyond tapping the source.</summary>
    private static bool HasNonTapCost(string statement)
    {
        int colon = statement.IndexOf(':');
        return colon >= 0 && (!string.Equals(statement[..colon].Trim(), "{T}", StringComparison.OrdinalIgnoreCase)
            || statement.IndexOf(':', colon + 1) >= 0);
    }

    /// <summary>Classifies how the source produces mana.</summary>
    private static AgentGoldfishProducerKind? GetProducerKind(string[] types)
    {
        if (HasType(types, "Land"))
        {
            return AgentGoldfishProducerKind.Land;
        }

        if (HasType(types, "Creature"))
        {
            return AgentGoldfishProducerKind.Dork;
        }

        return HasType(types, "Artifact") ? AgentGoldfishProducerKind.Rock : null;
    }

    /// <summary>Checks a type line for the requested card type.</summary>
    private static bool HasType(string[] types, string type) => types.Contains(type, StringComparer.OrdinalIgnoreCase);

    /// <summary>Converts a single mana symbol into its color.</summary>
    private static IReadOnlyList<ManaColor> SingleColor(ManaColor color) => [color];

    /// <summary>Collects the colors offered by the mana ability.</summary>
    private static IReadOnlyList<ManaColor> ReadColors(string symbols) =>
        Array.AsReadOnly(ManaSymbol.Matches(symbols)
            .Select(match => ManaCostParser.MapSymbol(match.Value.ToUpperInvariant())!.Value)
            .ToArray());

    /// <summary>Extracts a supported draw quantity from rules text.</summary>
    private static bool TryDrawCount(Match draw, out int count)
    {
        string quantity = draw.Groups["count"].Value;
        count = quantity.ToLowerInvariant() switch
        {
            "" or "one" => 1,
            "two" => 2,
            "three" => 3,
            "four" => 4,
            "five" => 5,
            "six" => 6,
            "seven" => 7,
            "eight" => 8,
            "nine" => 9,
            "ten" => 10,
            _ => -1
        };
        return count >= 0 || int.TryParse(quantity, NumberStyles.None, CultureInfo.InvariantCulture, out count);
    }

    /// <summary>Identifies restrictions on spending the produced mana.</summary>
    private static AgentGoldfishTutorRestriction GetRestriction(string restriction) => restriction.ToLowerInvariant() switch
    {
        "basic land" => AgentGoldfishTutorRestriction.BasicLand,
        "land" => AgentGoldfishTutorRestriction.Land,
        "creature" => AgentGoldfishTutorRestriction.Creature,
        "artifact" => AgentGoldfishTutorRestriction.Artifact,
        "enchantment" => AgentGoldfishTutorRestriction.Enchantment,
        "instant" => AgentGoldfishTutorRestriction.Instant,
        "sorcery" => AgentGoldfishTutorRestriction.Sorcery,
        "instant or sorcery" => AgentGoldfishTutorRestriction.InstantOrSorcery,
        _ => AgentGoldfishTutorRestriction.AnyCard
    };

    /// <summary>Removes parenthetical reminders before matching rules text.</summary>
    private static string StripReminderText(string text)
    {
        var remaining = new StringBuilder(text.Length);
        int depth = 0;
        foreach (char character in text)
        {
            if (character == '(')
            {
                if (depth == 0)
                {
                    remaining.Append(' ');
                }

                depth++;
            }
            else if (character == ')' && depth > 0)
            {
                depth--;
            }
            else if (depth == 0)
            {
                remaining.Append(character);
            }
        }

        return remaining.ToString();
    }
}
