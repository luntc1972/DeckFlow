namespace DeckFlow.Core.Content;

/// <summary>Thrown when any apply report write fails, including the initial placeholder before retagging
/// and refusal, final, or cancelled reports.</summary>
/// <remarks>If the write fails after items ran, those items may already have been re-distilled.</remarks>
/// <param name="path">The apply report destination.</param>
/// <param name="innerException">The error that prevented the report write.</param>
public sealed class RetagReportDestinationException(string path, Exception innerException)
    : IOException($"Cannot write the apply report at '{path}': {innerException.Message}", innerException);
