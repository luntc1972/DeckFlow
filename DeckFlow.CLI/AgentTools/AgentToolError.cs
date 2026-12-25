using System.Text.Json.Serialization;

namespace DeckFlow.CLI.AgentTools;

/// <summary>Machine-readable failure code and operator-facing message.</summary>
/// <param name="Code">Failure category.</param>
/// <param name="Message">Description of the failure.</param>
public sealed record AgentToolError(string Code, string Message)
{
    /// <summary>The unresolved initial-deck card names, when card resolution fails.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? UnresolvedCards { get; init; }
}
