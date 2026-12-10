namespace DeckFlow.Studio.Services;

/// <summary>Outcome of moving an artifact between storage areas.</summary>
/// <param name="Success">Whether both artifact files were moved.</param>
/// <param name="Message">User-facing outcome description.</param>
public sealed record PublishedArtifactMoveResult(bool Success, string Message);
