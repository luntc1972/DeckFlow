namespace DeckFlow.Core.Agent;

/// <summary>The next action for the preview package check.</summary>
public enum AgentPackageCheckAction
{
    /// <summary>The run does not need a check now.</summary>
    NothingToDo,

    /// <summary>The preview already holds a valid answer.</summary>
    Pinned,

    /// <summary>Attach the selected evidence to the preview.</summary>
    Attach,

    /// <summary>Observe the candidate.</summary>
    Observe,

    /// <summary>No action is available.</summary>
    None,
}
