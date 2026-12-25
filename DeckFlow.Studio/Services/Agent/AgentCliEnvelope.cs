using System.Text.Json;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>A CLI reply whose schema and invocation echoes have been validated.</summary>
/// <param name="Family">The reply family.</param>
/// <param name="SchemaVersion">The envelope schema version.</param>
/// <param name="Command">The echoed command or tool name.</param>
/// <param name="Ok">Whether the CLI reported success.</param>
/// <param name="RunId">The echoed run identifier, if present.</param>
/// <param name="PreviewId">The preview identifier, if present.</param>
/// <param name="Data">The reply payload, if present.</param>
/// <param name="Status">The run status, if present.</param>
/// <param name="ErrorCode">The CLI error code, if present.</param>
/// <param name="ErrorMessage">The CLI error message, if present.</param>
/// <param name="Warnings">The CLI warnings.</param>
internal sealed record AgentCliEnvelope(
    AgentCliEnvelopeFamily Family,
    int SchemaVersion,
    string Command,
    bool Ok,
    Guid? RunId,
    string? PreviewId,
    JsonElement? Data,
    JsonElement? Status,
    string? ErrorCode,
    string? ErrorMessage,
    IReadOnlyList<string> Warnings)
{
    internal IReadOnlyList<string> UnresolvedCards { get; init; } = [];
}
