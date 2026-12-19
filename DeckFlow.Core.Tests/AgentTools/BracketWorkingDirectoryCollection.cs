namespace DeckFlow.Core.Tests.AgentTools;

/// <summary>Runs bracket CLI tests that change the process working directory in isolation.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class BracketWorkingDirectoryCollection
{
    public const string Name = "Bracket working directory";
}
