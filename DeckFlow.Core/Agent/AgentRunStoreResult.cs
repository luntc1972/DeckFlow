using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>The value or stable error code returned by a run store operation.</summary>
public sealed record AgentRunStoreResult<T>
{
    /// <summary>The returned value when the operation succeeded.</summary>
    public T? Value { get; init; }

    /// <summary>The stable error code when the operation failed.</summary>
    public AgentErrorCode? Error { get; init; }

    /// <summary>Additional information about a failed preview preflight, when available.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Diagnostic { get; init; }

    internal static AgentRunStoreResult<T> Success(T value) => new() { Value = value };

    internal static AgentRunStoreResult<T> Failure(AgentErrorCode error) => new() { Error = error };
}
