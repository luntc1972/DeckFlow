using DeckFlow.CLI.AgentTools.Rulings;

namespace DeckFlow.CLI.Agent;

/// <summary>Represents an unnamed deck, a successful read, or an unavailable read.</summary>
internal sealed class AgentRunDeckRulingsResult
{
    private AgentRunDeckRulingsResult(IReadOnlyList<DeckRuling>? rulings, AgentRunDeckRulingsProblem? problem)
    {
        Rulings = rulings;
        Problem = problem;
    }

    /// <summary>Gets the answer for a run without a deck name.</summary>
    internal static AgentRunDeckRulingsResult NotNamed { get; } = new(null, null);

    /// <summary>Gets whether the run has no deck name.</summary>
    internal bool IsNotNamed => Rulings is null && Problem is null;

    /// <summary>Gets the deck's rulings on success, including an empty list if the deck has none.</summary>
    internal IReadOnlyList<DeckRuling>? Rulings { get; }

    /// <summary>Gets the failure reason when rulings are unavailable.</summary>
    internal AgentRunDeckRulingsProblem? Problem { get; }

    /// <summary>Gets the fixed sentence for an unavailable read, without path or file details.</summary>
    internal string? Message => Problem switch
    {
        AgentRunDeckRulingsProblem.NoFolder => "Saved card rulings were not used: no rulings folder is set.",
        AgentRunDeckRulingsProblem.FolderCannotBeUsed => "Saved card rulings were not used: the rulings folder cannot be used.",
        AgentRunDeckRulingsProblem.FileCouldNotBeRead => "Saved card rulings were not used: the rulings file could not be read.",
        _ => null
    };

    /// <summary>Returns the deck's rulings from a successful read.</summary>
    internal static AgentRunDeckRulingsResult Read(IReadOnlyList<DeckRuling> rulings) => new(rulings, null);

    /// <summary>Returns an unavailable answer with the given reason.</summary>
    internal static AgentRunDeckRulingsResult Unavailable(AgentRunDeckRulingsProblem problem) => new(null, problem);
}
