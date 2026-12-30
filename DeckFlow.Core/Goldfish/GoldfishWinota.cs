using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal static class GoldfishWinota
{
    private const string Name = "Winota, Joiner of Forces";
    private const string AttackText = "Whenever a non-Human creature you control attacks, look at the top six cards of your library. "
        + "You may put a Human creature card from among them onto the battlefield tapped and attacking. "
        + "It gains indestructible until end of turn. Put the rest of the cards on the bottom of your library in a random order.";

    internal static void Read(string name, bool creature, string[] lines, ref IReadOnlyList<Effect> effects,
        ref IReadOnlyList<int> effectLines, Dictionary<int, List<(int Start, int End)>> reads)
    {
        if (name != Name || !creature)
        {
            return;
        }

        int attack = Array.IndexOf(lines, AttackText);
        if (attack >= 0)
        {
            effects = [.. effects, new Effect(EffectKind.WinotaAttack, Trigger.Continuous, 1)];
            effectLines = [.. effectLines.Union([attack]).Order()];
            reads[attack] = [(0, lines[attack].Length)];
        }
    }

    internal static bool IsHuman(GoldfishCard creature) =>
        creature.CreatureSubtypes.Contains("Human", StringComparer.OrdinalIgnoreCase)
        || creature.OracleText.Split('\n', StringSplitOptions.TrimEntries).Any(line =>
            line.Equals("Changeling", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Changeling (", StringComparison.OrdinalIgnoreCase));
}
