namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Identifies a CLI observation tool.</summary>
public enum AgentObservationTool
{
    /// <summary>The <c>commander-categories</c> tool.</summary>
    CommanderCategories,

    /// <summary>The <c>discover</c> tool.</summary>
    Discover,

    /// <summary>The <c>candidates</c> tool.</summary>
    Candidates,

    /// <summary>The <c>spellbook</c> tool.</summary>
    Spellbook,

    /// <summary>The <c>cutlab</c> tool.</summary>
    CutLab,

    /// <summary>The <c>manabase</c> tool.</summary>
    ManaBase,

    /// <summary>The <c>bracket</c> tool.</summary>
    Bracket,

    /// <summary>The <c>analysis</c> tool.</summary>
    Analysis,

    /// <summary>The <c>compare</c> tool.</summary>
    Compare,

    /// <summary>The <c>diff</c> tool.</summary>
    Diff,

    /// <summary>The <c>category-suggest</c> tool.</summary>
    CategorySuggest,

    /// <summary>The <c>goldfish</c> tool.</summary>
    Goldfish,

    /// <summary>Compares candidate swaps on a saved deck revision.</summary>
    SwapTest
}
