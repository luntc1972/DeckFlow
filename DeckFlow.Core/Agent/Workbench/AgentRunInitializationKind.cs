namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Describes what Studio knows about whether initialization created a run.</summary>
public enum AgentRunInitializationKind
{
    /// <summary>The CLI confirmed creation and returned the new run ID.</summary>
    Created,

    /// <summary>Initialization did not create a run.</summary>
    NotCreated,

    /// <summary>Studio could not confirm whether initialization created a run.</summary>
    Unknown
}
