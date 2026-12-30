using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal static partial class TableCounterspell
{
    [GeneratedRegex(
        @"^counter target (?:(?<type>noncreature|creature|enchantment, instant, or sorcery|instant or sorcery|instant|sorcery|artifact|enchantment|planeswalker) )?"
        + @"spell(?: with mana value (?<max>[0-9]+) or less)?(?: unless its controller pays [^.]+)?[.!]?$",
        RegexOptions.IgnoreCase)]
    private static partial Regex Wording();

    private const string SwanBird = "Its controller creates a 2/2 blue Bird creature token with flying";
    private const string FlareAlternative = "You may sacrifice a nontoken blue creature rather than pay this spell's mana cost";

    internal sealed record Profile(bool IsCounter, bool CannotBeCountered, Match? Wording,
        (bool Permanent, Answer Answers, string Text, string Name, CardType Types) Inputs);

    private static (bool, Answer, string, string, CardType) Inputs(GoldfishCard card) =>
        (card.IsPermanent, card.Answers, card.OracleText, card.Name, card.Types);

    private static Profile GetProfile(GoldfishCard card) =>
        card.Counterspell is { } profile && profile.Inputs == Inputs(card) ? profile : ReadProfile(card);

    internal static Profile ReadProfile(GoldfishCard card)
    {
        bool isCounter = !card.IsPermanent
            && (card.Answers.HasFlag(Answer.Counterspell) || card.OracleText.Contains("counter target", StringComparison.OrdinalIgnoreCase));
        bool cannotBeCountered = card.OracleText.Replace('’', '\'').Split('\n', '.')
            .Select(line => line.Trim())
            .Any(line => line.StartsWith("this spell can't be countered", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith(card.Name + " can't be countered", StringComparison.OrdinalIgnoreCase));
        Match? wording = card.Types.HasFlag(CardType.Instant)
            ? card.OracleText.Split('\n', '.').Select(line => Wording().Match(line.Trim())).FirstOrDefault(match => match.Success)
            : null;
        return new Profile(isCounter, cannotBeCountered, wording, Inputs(card));
    }

    internal static bool CannotBeCountered(GoldfishCard spell) => GetProfile(spell).CannotBeCountered;

    internal static bool GivesCasterBird(GoldfishCard card) => card.Name == "Swan Song"
        && card.OracleText.Contains(SwanBird, StringComparison.OrdinalIgnoreCase);

    internal static bool CanSacrificeBlueCreature(GoldfishCard card) => card.Name == "Flare of Denial"
        && card.OracleText.Contains(FlareAlternative, StringComparison.OrdinalIgnoreCase);

    internal static bool ReadsAnswerRider(GoldfishCard card, string clause) => card.Name switch
    {
        "Dovin's Veto" => clause.Equals("This spell can't be countered", StringComparison.OrdinalIgnoreCase),
        "Swan Song" => clause.Equals(SwanBird, StringComparison.OrdinalIgnoreCase),
        "Flare of Denial" => clause.Equals(FlareAlternative, StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    internal static GoldfishCard WithCounterProtection(GoldfishCard spell) =>
        spell with { Counterspell = GetProfile(spell) with { CannotBeCountered = true } };

    internal static bool IsCounter(GoldfishCard card) => GetProfile(card).IsCounter;

    internal static bool IsSupported(GoldfishCard card) => GetProfile(card).Wording is not null;

    internal static bool Matches(GoldfishCard card, GoldfishCard spell)
    {
        if (GetProfile(card).Wording is not { } match)
        {
            return false;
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
