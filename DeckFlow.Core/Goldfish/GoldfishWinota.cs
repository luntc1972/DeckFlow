using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Recognizes Winota's native attack trigger and its Human test.</summary>
internal static class GoldfishWinota
{
    private const string Name = "Winota, Joiner of Forces";
    private const string AttackText = "Whenever a non-Human creature you control attacks, look at the top six cards of your library. "
        + "You may put a Human creature card from among them onto the battlefield tapped and attacking. "
        + "It gains indestructible until end of turn. Put the rest of the cards on the bottom of your library in a random order.";

    /// <summary>Adds Winota's attack effect when the profile matches the supported Oracle trigger.</summary>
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

    /// <summary>Checks the profile for the Human subtype or relevant type-changing text.</summary>
    internal static bool IsHuman(GoldfishCard creature) => IsCreatureType(creature, "Human");

    /// <summary>Checks whether the profile has the subtype or has changeling.</summary>
    internal static bool IsCreatureType(GoldfishCard creature, string creatureType) =>
        creature.CreatureSubtypes.Contains(creatureType, StringComparer.OrdinalIgnoreCase)
        || creature.OracleText.Split('\n', StringSplitOptions.TrimEntries).Any(line =>
            line.Equals("Changeling", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("Changeling (", StringComparison.OrdinalIgnoreCase));
}
