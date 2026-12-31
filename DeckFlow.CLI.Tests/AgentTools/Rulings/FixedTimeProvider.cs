namespace DeckFlow.CLI.Tests.AgentTools.Rulings;

/// <summary>Provides a fixed UTC timestamp for rulings tests.</summary>
internal sealed class FixedTimeProvider(DateTimeOffset timestamp) : TimeProvider
{
    /// <summary>Returns the timestamp supplied by the test.</summary>
    public override DateTimeOffset GetUtcNow() => timestamp;
}
