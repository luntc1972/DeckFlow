namespace DeckFlow.CLI.Tests.AgentTools.Rulings;

internal sealed class RulingsTestFolder : IDisposable
{
    internal string Path { get; } = Directory.CreateTempSubdirectory("deckflow-rulings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(Path, recursive: true);
}
