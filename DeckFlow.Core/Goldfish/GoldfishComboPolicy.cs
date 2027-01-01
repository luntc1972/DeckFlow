namespace DeckFlow.Core.Goldfish;

/// <summary>Prevents catalog shortcuts from bypassing the actual effects of listed combinations.</summary>
internal sealed class GoldfishComboPolicy(string[][] combinations)
{
    internal bool RequiresIndividualResolution(IReadOnlyList<string> pieces)
    {
        foreach (var names in combinations)
        {
            if (pieces.Count == names.Length && names.All(name => pieces.Contains(name, StringComparer.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return false;
    }
}
