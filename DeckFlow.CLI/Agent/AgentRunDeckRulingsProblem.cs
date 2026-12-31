namespace DeckFlow.CLI.Agent;

/// <summary>Identifies why saved rulings are unavailable to a run.</summary>
internal enum AgentRunDeckRulingsProblem
{
    /// <summary>The rulings folder setting is absent or blank.</summary>
    NoFolder,

    /// <summary>The configured folder failed validation.</summary>
    FolderCannotBeUsed,

    /// <summary>The store could not read the rulings file.</summary>
    FileCouldNotBeRead
}
