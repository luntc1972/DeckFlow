namespace DeckFlow.CLI.CategoryKnowledgeApi;

/// <summary>
/// Outcome of the one-call reachability check run before a CLI job reads remote category knowledge.
/// </summary>
/// <param name="Ok">True when the API answered with a processed deck count.</param>
/// <param name="Reason">Failure reason; null when <paramref name="Ok"/> is true.</param>
/// <param name="Message">Operator-facing, key-free description.</param>
public sealed record CategoryKnowledgePreflightResult(bool Ok, CategoryKnowledgeUnavailableReason? Reason, string Message);
