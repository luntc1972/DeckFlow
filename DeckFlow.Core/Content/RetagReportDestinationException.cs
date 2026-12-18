namespace DeckFlow.Core.Content;

/// <summary>Indicates that the apply report could not be written before retagging.</summary>
/// <param name="path">The apply report destination.</param>
/// <param name="innerException">The error that prevented the initial report write.</param>
public sealed class RetagReportDestinationException(string path, Exception innerException)
    : IOException($"Cannot write the apply report at '{path}': {innerException.Message}", innerException);
