namespace DeckFlow.Studio.ViewModels;

/// <summary>Download payload or operator-facing failure message.</summary>
public sealed record YoutubeExportResult(string? FileName = null, string? ContentType = null, byte[]? Content = null, string? Message = null);
