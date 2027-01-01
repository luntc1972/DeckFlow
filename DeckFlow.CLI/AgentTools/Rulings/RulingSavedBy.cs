namespace DeckFlow.CLI.AgentTools.Rulings;

/// <summary>Identifies who saved a card ruling.</summary>
internal enum RulingSavedBy
{
    /// <summary>The deck owner saved the ruling.</summary>
    Owner,

    /// <summary>A supervised agent saved the ruling.</summary>
    Agent
}
