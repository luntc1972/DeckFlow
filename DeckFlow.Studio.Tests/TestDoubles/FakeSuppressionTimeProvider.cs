namespace DeckFlow.Studio.Tests;

internal sealed class FakeSuppressionTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
