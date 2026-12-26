namespace DeckFlow.Web.Services.Tools;

/// <summary>Defines the home page headline rotation.</summary>
public static class HeadlineWorkflows
{
    private static readonly (string Key, string Description)[] Rotation =
    [
        ("deck-analysis", "Five-step external-AI workflow: load your deck, pick your questions, and get back a structured review — one paste, one round-trip."),
        ("cut-lab", "Set your build goals and lock the cards you want to keep before trimming an oversized Commander deck."),
        ("manabase", "Score your lands and colored mana sources, accounting for mana rocks, mana creatures, and tapped lands."),
        ("bracket", "Find your Commander deck’s bracket based on Game Changers, combos, land denial, and extra-turn plans."),
        ("deck-history", "Save deck snapshots with notes, compare versions, and track changes in a file you own.")
    ];

    /// <summary>Returns the configured headlines in rotation order for the visible tools.</summary>
    public static IReadOnlyList<HeadlineWorkflow> Visible(IEnumerable<ToolDefinition> visibleTools) =>
        Rotation
            .Join(
                visibleTools,
                headline => headline.Key,
                tool => tool.Key,
                (headline, tool) => new HeadlineWorkflow { Tool = tool, Description = headline.Description })
            .ToArray();
}
