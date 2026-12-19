namespace DeckFlow.Core.Content;

/// <summary>Indicates that the database lacks tables required for a retag preview.</summary>
/// <param name="missingTables">The tables required by the preview query that are absent.</param>
public sealed class MissingContentSchemaException(IReadOnlyList<string> missingTables)
    : InvalidOperationException(
        $"The database is missing the content schema tables: {string.Join(", ", missingTables)}. Initialize the Content KB schema before previewing.");
