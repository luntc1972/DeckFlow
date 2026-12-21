namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Carries the reviewed spec and budget limits for agent init.</summary>
public sealed record AgentInitializeRunRequest
{
    /// <summary>Gets the reviewed full run spec.</summary>
    public required AgentWorkbenchRunSpec Spec { get; init; }

    /// <summary>Gets the budget limits.</summary>
    public required AgentBudget Budget { get; init; }

    /// <summary>Checks the optional run ID and required deck and commander identities.</summary>
    public string? Validate()
    {
        if (Spec.RunId == Guid.Empty)
        {
            return "Run ID must be nonempty.";
        }

        return Spec.CanonicalCards.ContainsKey(Guid.Empty) || Spec.InitialDeck.Any(card => card.CardId == Guid.Empty)
            || Spec.Commanders.Any(commander => commander.CardId == Guid.Empty)
            ? "Card IDs must be nonempty."
            : null;
    }
}
