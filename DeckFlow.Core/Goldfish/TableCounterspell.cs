using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal static partial class TableCounterspell
{
    [GeneratedRegex(
        @"^counter target (?:(?<type>noncreature|creature|instant or sorcery|instant|sorcery|artifact|enchantment|planeswalker) )?"
        + @"spell(?: with mana value (?<max>[0-9]+) or less)?(?: unless its controller pays [^.]+)?[.!]?$",
        RegexOptions.IgnoreCase)]
    private static partial Regex Wording();

    internal static bool CannotBeCountered(GoldfishCard spell) => spell.OracleText.Replace('’', '\'').Split('\n', '.')
        .Select(line => line.Trim())
        .Any(line => line.StartsWith("this spell can't be countered", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith(spell.Name + " can't be countered", StringComparison.OrdinalIgnoreCase));

    internal static bool IsCounter(GoldfishCard card) =>
        !card.IsPermanent
        && (card.Answers.HasFlag(Answer.Counterspell) || card.OracleText.Contains("counter target", StringComparison.OrdinalIgnoreCase));

    private static Match? Read(GoldfishCard card) => card.OracleText.Split('\n', '.')
        .Select(line => Wording().Match(line.Trim())).FirstOrDefault(match => match.Success);

    internal static bool IsSupported(GoldfishCard card) => card.Types.HasFlag(CardType.Instant) && Read(card) is not null;

    internal static bool Matches(GoldfishCard card, GoldfishCard spell)
    {
        if (!card.Types.HasFlag(CardType.Instant) || Read(card) is not { } match)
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
                "instant or sorcery" => (spell.Types & (CardType.Instant | CardType.Sorcery)) != 0,
                "instant" => spell.Types.HasFlag(CardType.Instant),
                "sorcery" => spell.Types.HasFlag(CardType.Sorcery),
                "artifact" => spell.Types.HasFlag(CardType.Artifact),
                "enchantment" => spell.Types.HasFlag(CardType.Enchantment),
                "planeswalker" => spell.TablePlaneswalker,
                _ => false,
            });
    }
}
