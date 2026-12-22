namespace DeckFlow.Core.Agent;

/// <summary>The result of reading a value from a committed agent run.</summary>
/// <typeparam name="T">The value type returned by the read.</typeparam>
public sealed record AgentRunRead<T>
{
    /// <summary>The outcome of the read.</summary>
    public required AgentRunReadStatus Status { get; init; }

    /// <summary>The value returned by a successful read.</summary>
    public T? Value { get; init; }

    /// <summary>The time of the read according to the reader's clock.</summary>
    public DateTimeOffset ReadAt { get; init; }

    /// <summary>A short diagnostic reason suitable for logs.</summary>
    public string? Detail { get; init; }
}
