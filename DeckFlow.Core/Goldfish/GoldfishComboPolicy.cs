namespace DeckFlow.Core.Goldfish;

/// <summary>Prevents catalog shortcuts from bypassing the actual effects of listed combinations.</summary>
internal sealed class GoldfishComboPolicy(string[][] combinations, GoldfishComboPolicy.Loop[]? loops = null)
{
    internal sealed record Loop(string[] Pieces, GoldfishCard.EffectKind Activate, bool UseTreasures, int FoodCost)
    {
        internal bool Accepts(int index, GoldfishCard card) =>
            string.Equals(Pieces[index], card.Name, StringComparison.OrdinalIgnoreCase);
    }

    internal Loop? FindLoop(IReadOnlyList<string> pieces)
    {
        foreach (var loop in loops ?? [])
        {
            if (Matches(loop.Pieces, pieces))
            {
                return loop;
            }
        }
        return null;
    }

    private static bool Matches(string[] names, IReadOnlyList<string> pieces) =>
        pieces.Count == names.Length && names.All(name => pieces.Contains(name, StringComparer.OrdinalIgnoreCase));

    internal bool RequiresIndividualResolution(IReadOnlyList<string> pieces)
    {
        foreach (var names in combinations)
        {
            if (Matches(names, pieces))
            {
                return true;
            }
        }
        return false;
    }
}
