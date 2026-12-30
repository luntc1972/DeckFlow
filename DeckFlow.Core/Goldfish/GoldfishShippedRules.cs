namespace DeckFlow.Core.Goldfish;

/// <summary>Loads card rules from the embedded reading files and indexes them by card name.</summary>
internal static class GoldfishShippedRules
{
    private const string ResourcePrefix = "DeckFlow.Core.Goldfish.CardRules.";
    private static readonly Lazy<(IReadOnlyList<(string File, GoldfishReading Reading)> Readings,
        ILookup<string, GoldfishReading> ByCard)> Embedded = new(() => Load(EmbeddedFiles()));

    /// <summary>The embedded readings grouped by card for deck profiling.</summary>
    internal static ILookup<string, GoldfishReading> ByCard => Embedded.Value.ByCard;

    /// <summary>The validated embedded readings and their filenames for source-level checks.</summary>
    internal static IReadOnlyList<(string File, GoldfishReading Reading)> Readings => Embedded.Value.Readings;

    /// <summary>Parses one reading file and checks the restrictions specific to shipped rules.</summary>
    internal static IReadOnlyList<GoldfishReading> Read(string file, string text)
    {
        GoldfishReadingResult result = GoldfishReadingReader.Read(text);
        if (result.Errors.Count > 0)
        {
            throw new InvalidDataException($"{file}: {string.Join(" ", result.Errors)}");
        }

        // The reader reports superseded approximations as warnings and removes them from the result.
        if (result.Warnings.Count > 0)
        {
            throw new InvalidDataException($"{file}: shipped rules require the exact 'effects' outcome. {string.Join(" ", result.Warnings)}");
        }

        foreach (GoldfishReading reading in result.Readings)
        {
            string line = GoldfishReadingReader.NormalizeLine(reading.Line);
            string? reason = reading switch
            {
                { Outcome: not GoldfishReadingOutcome.Effects } => "shipped rules require the exact 'effects' outcome",
                _ when reading.Effects.Count(effect => effect.Trigger == GoldfishCard.Trigger.Activation) > 1
                    => "shipped rules allow at most one activated effect per line",
                _ when line.Contains("Activate only", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("Activate this ability only", StringComparison.OrdinalIgnoreCase)
                    => "shipped rules cannot model 'Activate only' restrictions",
                _ when GoldfishPlayer.ModelFor(reading.Card) is { } note => $"the card already has a simulation note ({note})",
                _ => null,
            };
            if (reason is not null)
            {
                throw new InvalidDataException($"{file}: {reading.Card}, \"{reading.Line}\": {reason}.");
            }
        }

        return result.Readings;
    }

    /// <summary>Loads readings and requires each card's rules to be in one file so the reader can enforce per-card limits.</summary>
    internal static (IReadOnlyList<(string File, GoldfishReading Reading)> Readings, ILookup<string, GoldfishReading> ByCard) Load(
        IEnumerable<(string File, string Text)> files)
    {
        var readings = files.SelectMany(entry => Read(entry.File, entry.Text).Select(reading => (entry.File, Reading: reading))).ToList();
        foreach (var card in readings.GroupBy(entry => entry.Reading.Card, StringComparer.OrdinalIgnoreCase))
        {
            string[] cardFiles = card.Select(entry => entry.File).Distinct(StringComparer.Ordinal).Take(2).ToArray();
            if (cardFiles.Length > 1)
            {
                throw new InvalidDataException($"{card.Key}: shipped rules must be in one file, but were found in {cardFiles[0]} and {cardFiles[1]}.");
            }
        }

        return (readings.AsReadOnly(), readings.ToLookup(entry => entry.Reading.Card, entry => entry.Reading, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Reads the rule files from the assembly manifest.</summary>
    private static IEnumerable<(string File, string Text)> EmbeddedFiles()
    {
        var assembly = typeof(GoldfishShippedRules).Assembly;
        foreach (string resource in assembly.GetManifestResourceNames().Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            string file = resource[ResourcePrefix.Length..];
            using var stream = assembly.GetManifestResourceStream(resource) ?? throw new InvalidDataException($"{file}: embedded resource is missing.");
            using var reader = new StreamReader(stream);
            yield return (file, reader.ReadToEnd());
        }
    }
}
