using System.Text.RegularExpressions;

namespace DeckFlow.Core.Agent;

/// <summary>Normalizes and validates deck names used by agent runs and rulings.</summary>
public static class AgentDeckName
{
    /// <summary>Lowercases a deck name using invariant casing.</summary>
    public static string Normalize(string deckName) => deckName.ToLowerInvariant();

    /// <summary>Checks whether a deck name is already normalized and at most 64 characters.</summary>
    public static bool IsValid(string deckName) =>
        deckName.Length <= 64 && Regex.IsMatch(deckName, @"\A[a-z0-9]+(-[a-z0-9]+)*\z");
}
