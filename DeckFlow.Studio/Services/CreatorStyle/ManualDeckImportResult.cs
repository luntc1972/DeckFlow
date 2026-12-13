namespace DeckFlow.Studio.Services.CreatorStyle;

/// <summary>The outcome of adding a deck to a builder by URL.</summary>
/// <param name="Error">Owner-facing error when the import fails.</param>
/// <param name="DeckId">Platform deck identifier when the import succeeds.</param>
public sealed record ManualDeckImportResult(string? Error, string? DeckId);
