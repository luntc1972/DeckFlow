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

    /// <summary>Returns only the readings for the given card names, preserving validation errors.</summary>
    public GoldfishReadingResult ForCards(IEnumerable<string> names)
    {
        var cards = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new GoldfishReadingResult(Readings.Where(reading => cards.Contains(reading.Card)).ToArray(), Errors);
    }

    /// <summary>Validation errors with JSON locations.</summary>
    public IReadOnlyList<string> Errors { get; }
}
