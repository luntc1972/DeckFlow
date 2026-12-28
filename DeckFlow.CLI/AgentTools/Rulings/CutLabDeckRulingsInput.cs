using DeckFlow.Core.CutLab;

namespace DeckFlow.CLI.AgentTools.Rulings;

/// <summary>Holds the saved rulings and lookup warning for Cut Lab analysis.</summary>
internal sealed record CutLabDeckRulingsInput(
    string DeckName, string Folder, IReadOnlyList<DeckRuling> Rulings, string? Warning)
{
    /// <summary>Loads saved rulings for the requested deck.</summary>
    internal static CutLabDeckRulingsInput Load(string? rulingsDirOption, string deckName, Func<string, string?> getEnv)
    {
        string folder = RulingsFolderResolver.Resolve(rulingsDirOption, getEnv);
        string deckKey = RulingRules.NormalizeDeckName(deckName, "No analysis was run.");
        var decks = new RulingsStore(folder, TimeProvider.System).Read().Decks;
        IReadOnlyList<DeckRuling> rulings = decks.TryGetValue(deckKey, out var saved) ? saved : [];
        string? warning = null;
        if (rulings.Count == 0)
        {
            var names = decks.Where(pair => pair.Value.Count > 0)
                .Select(pair => pair.Key).Order(StringComparer.Ordinal).ToArray();
            string available = names.Length == 0 ? "none" : string.Join(", ", names);
            warning = $"No rulings are saved for deck '{deckKey}'. Decks with rulings: {available}.";
        }

        return new CutLabDeckRulingsInput(deckKey, folder, rulings, warning);
    }

    /// <summary>Converts the saved rulings to Cut Lab role overrides.</summary>
    internal IReadOnlyList<CutLabRoleOverride> ToRoleOverrides() =>
        Rulings.Select(ruling => new CutLabRoleOverride
        {
            Name = ruling.Name,
            Added = ruling.Add,
            Removed = ruling.Remove,
        }).ToArray();
}
