namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Maps observation tools to registered CLI names.</summary>
public static class AgentObservationToolExtensions
{
    /// <summary>Gets the exact CLI tool name.</summary>
    public static string ToCliName(this AgentObservationTool tool) => tool switch
    {
        AgentObservationTool.CommanderCategories => "commander-categories",
        AgentObservationTool.Discover => "discover",
        AgentObservationTool.Candidates => "candidates",
        AgentObservationTool.Spellbook => "spellbook",
        AgentObservationTool.CutLab => "cutlab",
        AgentObservationTool.ManaBase => "manabase",
        AgentObservationTool.Bracket => "bracket",
        AgentObservationTool.Analysis => "analysis",
        AgentObservationTool.Compare => "compare",
        AgentObservationTool.Diff => "diff",
        AgentObservationTool.CategorySuggest => "category-suggest",
        AgentObservationTool.Goldfish => "goldfish",
        AgentObservationTool.SwapTest => "swap-test",
        _ => throw new ArgumentOutOfRangeException(nameof(tool))
    };
}
