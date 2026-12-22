namespace DeckFlow.Studio.Services.Agent;

/// <summary>The parsed CLI envelope or the reason it was rejected.</summary>
/// <param name="Envelope">The validated envelope, if available.</param>
/// <param name="Problem">The reason parsing did not produce an envelope.</param>
/// <param name="ReceivedSchemaVersion">The bounded schema diagnostic, if applicable.</param>
internal sealed record AgentCliEnvelopeParseResult(
    AgentCliEnvelope? Envelope,
    AgentCliEnvelopeProblem Problem,
    string? ReceivedSchemaVersion);
