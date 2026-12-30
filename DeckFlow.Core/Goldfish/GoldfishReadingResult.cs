namespace DeckFlow.Core.Goldfish;

/// <summary>The complete readings from valid JSON, or the errors that prevented reading it.</summary>
public sealed record GoldfishReadingResult
{
    /// <summary>Contains the validated readings and any parsing or validation messages.</summary>
    internal GoldfishReadingResult(IReadOnlyList<GoldfishReading> readings, IReadOnlyList<string> errors, IReadOnlyList<string>? warnings = null)
    {
        Readings = readings;
        Errors = errors;
        Warnings = warnings ?? Array.Empty<string>();
    }

    /// <summary>Validated readings, empty if any errors occurred.</summary>
    public IReadOnlyList<GoldfishReading> Readings { get; }

    /// <summary>Returns only the readings for the given card names, preserving validation errors.</summary>
    public GoldfishReadingResult ForCards(IEnumerable<string> names)
    {
        var cards = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new GoldfishReadingResult(Readings.Where(reading => cards.Contains(reading.Card)).ToArray(), Errors, Warnings);
    }

    /// <summary>Validation errors with JSON locations.</summary>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>Readings superseded by a stronger interpretation of the same line.</summary>
    public IReadOnlyList<string> Warnings { get; }
}
