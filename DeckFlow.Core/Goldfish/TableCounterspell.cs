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

    private const string SwanBird = "Its controller creates a 2/2 blue Bird creature token with flying";
    private const string FlareAlternative = "You may sacrifice a nontoken blue creature rather than pay this spell's mana cost";

    /// <summary>Stores the supported counterspell target restrictions and additional effects.</summary>
    internal sealed record Profile(bool IsCounter, bool CannotBeCountered, Match? Wording,
        (bool Permanent, Answer Answers, string Text, string Name, CardType Types) Inputs);

    /// <summary>Carries the target spell and table facts used to evaluate a counterspell.</summary>
    private static (bool, Answer, string, string, CardType) Inputs(GoldfishCard card) =>
        (card.IsPermanent, card.Answers, card.OracleText, card.Name, card.Types);

    /// <summary>Returns the stored profile used to evaluate the card as a counterspell.</summary>
    private static Profile GetProfile(GoldfishCard card) =>
        card.Counterspell is { } profile && profile.Inputs == Inputs(card) ? profile : ReadProfile(card);

    /// <summary>Parses a supported counterspell's target restrictions and associated clauses.</summary>
    internal static Profile ReadProfile(GoldfishCard card)
    {
        bool isCounter = !card.IsPermanent
            && (HandlesStackSpell(card) || card.Answers.HasFlag(Answer.Counterspell) || card.OracleText.Contains("counter target", StringComparison.OrdinalIgnoreCase));
        bool cannotBeCountered = card.OracleText.Replace('’', '\'').Split('\n', '.')
            .Select(line => line.Trim())
            .Any(line => line.StartsWith("this spell can't be countered", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith(card.Name + " can't be countered", StringComparison.OrdinalIgnoreCase));
        Match? wording = card.Types.HasFlag(CardType.Instant)
            ? card.OracleText.Split('\n', '.').Select(line => Wording().Match(line.Trim())).FirstOrDefault(match => match.Success)
            : null;
        return new Profile(isCounter, cannotBeCountered, wording, Inputs(card));
    }

    /// <summary>Identifies stack responses whose text is outside the single-target counter grammar.</summary>
    private static bool HandlesStackSpell(GoldfishCard card) =>
        (card.Types & CardType.Instant) != 0 && card.Name switch
        {
            "Reverse the Polarity" => card.OracleText.Contains("Counter all other spells", StringComparison.OrdinalIgnoreCase),
            "Bilbo's Gambit" => card.OracleText.Contains("Return target spell", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };

    /// <summary>Checks whether the spell is protected from countering.</summary>
    internal static bool CannotBeCountered(GoldfishCard spell) => GetProfile(spell).CannotBeCountered;

    /// <summary>Detects the counterspell rider that gives the countered spell's controller a Bird.</summary>
    internal static bool GivesCasterBird(GoldfishCard card) => card.Name == "Swan Song"
        && card.OracleText.Contains(SwanBird, StringComparison.OrdinalIgnoreCase);

    /// <summary>Identifies the additional cost requiring a blue creature sacrifice.</summary>
    internal static bool CanSacrificeBlueCreature(GoldfishCard card) => card.Name == "Flare of Denial"
        && card.OracleText.Contains(FlareAlternative, StringComparison.OrdinalIgnoreCase);

    /// <summary>Checks whether a modeled counterspell rider is accounted for by the reader.</summary>
    internal static bool ReadsAnswerRider(GoldfishCard card, string clause) => card.Name switch
    {
        "Dovin's Veto" => clause.Equals("This spell can't be countered", StringComparison.OrdinalIgnoreCase),
        "Swan Song" => clause.Equals(SwanBird, StringComparison.OrdinalIgnoreCase),
        "Flare of Denial" => clause.Equals(FlareAlternative, StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    /// <summary>Marks a spell as protected against counterspells for its current cast.</summary>
    internal static GoldfishCard WithCounterProtection(GoldfishCard spell) =>
        spell with { Counterspell = GetProfile(spell) with { CannotBeCountered = true } };

    /// <summary>Checks whether the card is a candidate counterspell.</summary>
    internal static bool IsCounter(GoldfishCard card) => GetProfile(card).IsCounter;

    /// <summary>Indicates that the counterspell has a supported playable profile.</summary>
    internal static bool IsSupported(GoldfishCard card) => GetProfile(card).Wording is not null || HandlesStackSpell(card);

    /// <summary>Checks whether the pending spell satisfies the counterspell's target restrictions.</summary>
    internal static bool Matches(GoldfishCard card, GoldfishCard spell)
    {
        if (GetProfile(card).Wording is not { } match)
        {
            return HandlesStackSpell(card);
        }

        Group max = match.Groups["max"];
        return (!max.Success || (int.TryParse(max.Value, out int limit) && spell.ManaValue <= limit))
            && (match.Groups["type"].Value.ToLowerInvariant() switch
            {
                "" => true,
                "noncreature" => !spell.IsCreature,
                "creature" => spell.IsCreature,
                "enchantment, instant, or sorcery" =>
                    (spell.Types & (CardType.Enchantment | CardType.Instant | CardType.Sorcery)) != 0,
                "instant or sorcery" => (spell.Types & (CardType.Instant | CardType.Sorcery)) != 0,
                "instant" => spell.Types.HasFlag(CardType.Instant),
                "sorcery" => spell.Types.HasFlag(CardType.Sorcery),
                "artifact" => spell.Types.HasFlag(CardType.Artifact),
                "enchantment" => spell.Types.HasFlag(CardType.Enchantment),
                "planeswalker" => spell.IsPlaneswalker,
                _ => false,
            });
    }
}
