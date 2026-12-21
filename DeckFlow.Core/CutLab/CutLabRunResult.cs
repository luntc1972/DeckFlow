namespace DeckFlow.Core.CutLab;

/// <summary>Outcome of a shared Cut Lab run: deck-source intake, analysis, and state serialization.</summary>
public sealed record CutLabRunResult
{
    /// <summary>The analysis outcome; null for empty input or any failure.</summary>
    public CutLabAnalysisResult? Analysis { get; init; }

    /// <summary>The serialized working-session JSON for the successful analysis state; null on failure.</summary>
    public string? SerializedStateJson { get; init; }

    /// <summary>Imported deck name, when the source supplied one.</summary>
    public string? DeckName { get; init; }

    /// <summary>User-facing error for a hard failure; null on success or empty input.</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>Non-blocking warnings collected during intake and analysis, in emission order.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}
