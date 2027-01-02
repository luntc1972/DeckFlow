using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Recognizes supported counterspell wording and checks whether a counter has a legal target.</summary>
internal static partial class TableCounterspell
{
    /// <summary>Describes the supported clauses parsed from a counterspell's Oracle wording.</summary>
    [GeneratedRegex(
        @"^counter target (?:(?<type>noncreature|creature|enchantment, instant, or sorcery|instant or sorcery|instant|sorcery|artifact|enchantment|planeswalker) )?"
        + @"spell(?: with mana value (?<max>[0-9]+) or less)?(?: unless its controller pays [^.]+)?[.!]?$",
        RegexOptions.IgnoreCase)]
    private static partial Regex Wording();

    internal sealed record DeclinedGift(string Line, string Reminder, string Rider);

    /// <summary>Describes only the instructions played by the response policy.</summary>
    internal sealed record Rule(string Line, bool Uncounterable, ManaColor Sacrifice, TableControllerToken? ControllerToken,
        int? ProliferateAtMost, bool AllOthers, bool ReturnToHand, DeclinedGift? Gift,
        bool FreeWithCommander, int ControllerTreasures)
    {
        internal bool MatchesText(string text, bool local)
        {
            if (text == Line)
            {
                // Sparse bundled fixtures can omit the gift. A local declaration must match the whole spell.
                return Gift is null || !local;
            }
            if (AllOthers)
            {
                // The policy chooses this mode only. Leave all other modes unread.
                return text.StartsWith(Line + "\n• ", StringComparison.Ordinal)
                    && text[Line.Length..].Split('\n', StringSplitOptions.RemoveEmptyEntries)
                        .All(part => part.StartsWith("• ", StringComparison.Ordinal) && part != Line[(Line.IndexOf('\n') + 1)..]);
            }
            if (ControllerTreasures > 0)
            {
                string subject = ControllerTreasures == 1 ? "It's an artifact" : "They're artifacts";
                return text == Line + $" ({subject} with \"{{T}}, Sacrifice this token: Add one mana of any color.\")";
            }
            if (Gift is { } gift)
            {
                string instructions = $"\n{Line} {gift.Rider}";
                return text == gift.Line + instructions || text == $"{gift.Line} {gift.Reminder}{instructions}";
            }
            return ProliferateAtMost is not null && text == Line
                + " (Choose any number of permanents and/or players, then give each another counter of each kind already there.)";
        }
    }

    /// <summary>Stores the supported counterspell target restrictions and additional effects.</summary>
    internal sealed record Profile(bool IsCounter, bool CannotBeCountered, Match? Wording, Rule? Rule,
        (bool Permanent, Answer Answers, string Text, string Name, CardType Types) Inputs);

    /// <summary>Carries the target spell and table facts used to evaluate a counterspell.</summary>
    private static (bool, Answer, string, string, CardType) Inputs(GoldfishCard card) =>
        (card.IsPermanent, card.Answers, card.OracleText, card.Name, card.Types);

    /// <summary>Returns the stored profile used to evaluate the card as a counterspell.</summary>
    private static Profile GetProfile(GoldfishCard card) =>
        card.Counterspell is { } profile && profile.Inputs == Inputs(card) ? profile : ReadProfile(card);

    /// <summary>Parses a supported counterspell's target restrictions and associated clauses.</summary>
    internal static Profile ReadProfile(GoldfishCard card, GoldfishCardRules? rules = null)
    {
        var rule = (rules ?? GoldfishCardRules.Default).Counterspell(card.Name, card.Types, card.OracleText, out bool managed, out _);
        if (managed && (rule is null || card.IsPermanent))
        {
            // A disabled or stale printed response must not fall through to generic counter parsing.
            return new(false, false, null, null, Inputs(card));
        }
        bool isCounter = !card.IsPermanent
            && (rule is not null || card.Answers.HasFlag(Answer.Counterspell) || card.OracleText.Contains("counter target", StringComparison.OrdinalIgnoreCase));
        bool cannotBeCountered = card.OracleText.Replace('’', '\'').Split('\n', '.')
            .Select(line => line.Trim())
            .Any(line => line.StartsWith("this spell can't be countered", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith(card.Name + " can't be countered", StringComparison.OrdinalIgnoreCase));
        Match? wording = card.Types.HasFlag(CardType.Instant)
            ? card.OracleText.Split('\n', '.').Select(line => Wording().Match(line.Trim())).FirstOrDefault(match => match.Success)
            : null;
        return new Profile(isCounter, rule?.Uncounterable ?? cannotBeCountered, wording, rule, Inputs(card));
    }

    /// <summary>Returns the exact printed response for the currently bound card.</summary>
    internal static Rule? Response(GoldfishCard card) => GetProfile(card).Rule;

    /// <summary>Matches the two stack interactions without a singular counter-target instruction.</summary>
    private static bool HandlesStackSpell(GoldfishCard card) =>
        Response(card) is { AllOthers: true } or { ReturnToHand: true };

    internal static bool CannotBeCountered(GoldfishCard spell) => GetProfile(spell).CannotBeCountered;

    internal static bool ReadsAnswerRider(GoldfishCard card, string clause) =>
        card.Counterspell?.Rule is { } rule
        && rule.Line.Split('\n', '.').Any(part => part.Trim() == clause.TrimEnd('.'));

    /// <summary>Marks a spell as protected against counterspells for its current cast.</summary>
    internal static GoldfishCard WithCounterProtection(GoldfishCard spell) =>
        spell with { Counterspell = GetProfile(spell) with { CannotBeCountered = true } };

    /// <summary>Checks whether the card is a candidate counterspell.</summary>
    internal static bool IsCounter(GoldfishCard card) => GetProfile(card).IsCounter;

    /// <summary>Indicates that the counterspell has a supported playable profile.</summary>
    internal static bool IsSupported(GoldfishCard card) => GetProfile(card).Wording is not null || HandlesStackSpell(card);

    /// <summary>Checks whether the pending spell satisfies the counterspell's target restrictions.</summary>
    internal static bool Matches(GoldfishCard card, GoldfishCard spell) =>
        Matches(card, spell.Types, spell.IsCreature, spell.IsPlaneswalker, spell.ManaValue);

    /// <summary>A rival's abstract counter is an instant of unknown value above our own spell.</summary>
    internal static bool CanDefendAgainstRivalCounter(GoldfishCard card) =>
        Response(card)?.AllOthers != true && Matches(card, CardType.Instant, false, false, null);

    private static bool Matches(GoldfishCard card, CardType types, bool creature, bool planeswalker, double? manaValue)
    {
        if (GetProfile(card).Wording is not { } match)
        {
            return HandlesStackSpell(card);
        }

        Group max = match.Groups["max"];
        return (!max.Success || (int.TryParse(max.Value, out int limit) && manaValue <= limit))
            && (match.Groups["type"].Value.ToLowerInvariant() switch
            {
                "" => true,
                "noncreature" => !creature,
                "creature" => creature,
                "enchantment, instant, or sorcery" =>
                    (types & (CardType.Enchantment | CardType.Instant | CardType.Sorcery)) != 0,
                "instant or sorcery" => (types & (CardType.Instant | CardType.Sorcery)) != 0,
                "instant" => types.HasFlag(CardType.Instant),
                "sorcery" => types.HasFlag(CardType.Sorcery),
                "artifact" => types.HasFlag(CardType.Artifact),
                "enchantment" => types.HasFlag(CardType.Enchantment),
                "planeswalker" => planeswalker,
                _ => false,
            });
    }
}
