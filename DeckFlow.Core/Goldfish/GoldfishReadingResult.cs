namespace DeckFlow.Core.Goldfish;

/// <summary>The complete readings from valid JSON, or the errors that prevented reading it.</summary>
public sealed record GoldfishReadingResult
{
    internal GoldfishReadingResult(IReadOnlyList<GoldfishReading> readings, IReadOnlyList<string> errors)
    {
        Readings = readings;
        Errors = errors;
    }

    /// <summary>Validated readings, empty if any errors occurred.</summary>
    public IReadOnlyList<GoldfishReading> Readings { get; }

    /// <summary>Validation errors with JSON locations.</summary>
    public IReadOnlyList<string> Errors { get; }
}
