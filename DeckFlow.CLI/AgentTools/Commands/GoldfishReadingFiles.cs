using System.Text;
using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Goldfish;

namespace DeckFlow.CLI.AgentTools.Commands;

/// <summary>Validates and selects saved card readings for a simulation.</summary>
internal sealed class GoldfishReadingFiles(string dataDirectory)
{
    private const string FileName = "goldfish-card-readings.json";
    private const string MissingReadingsHash = "no-file";
    private readonly string _path = Path.Combine(dataDirectory, FileName);

    /// <summary>Carries the selected readings and their provenance.</summary>
    internal sealed record Selection(IReadOnlyList<GoldfishReadingResult> Readings, string? NewContents,
        string? OriginalContents, string? ReadingsHash);

    /// <summary>Associates a saved reading with its source information.</summary>
    private sealed record Entry(GoldfishReading Reading, JsonElement Json, string OracleHash)
    {
        internal (string Card, string Line) Key => (Reading.Card.ToUpperInvariant(), GoldfishReadingReader.NormalizeLine(Reading.Line));
    }

    /// <summary>Hashes the bounded input so a later run can identify the same readings.</summary>
    internal static async Task<string?> ReadHashAsync(string dataDirectory, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            string contents = await ReadBoundedAsync(Path.Combine(dataDirectory, FileName), cancellationToken).ConfigureAwait(false);
            return HashContents(contents);
        }
        catch (FileNotFoundException)
        {
            return MissingReadingsHash;
        }
        catch (DirectoryNotFoundException)
        {
            return MissingReadingsHash;
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            return null;
        }
    }

    /// <summary>Chooses the applicable readings for the requested deck.</summary>
    internal async Task<Selection> SelectAsync(IReadOnlyList<GoldfishDeck> decks, string? importPath, List<string> warnings,
        CancellationToken cancellationToken)
    {
        var cards = decks.Select(deck => deck.Commanders.Concat(deck.Library).DistinctBy(card => card.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(card => card.Name, card => card.ComputeOracleHash(), StringComparer.OrdinalIgnoreCase)).ToArray();
        var imported = new List<Entry>();
        if (importPath is not null)
        {
            try
            {
                string json = await ReadBoundedAsync(importPath, cancellationToken).ConfigureAwait(false);
                var result = RequireValid(json);
                using var document = JsonDocument.Parse(json);
                var entries = document.RootElement;
                var accepted = new Dictionary<GoldfishReading, string>();
                var importWarnings = new List<string>();
                for (int seat = 0; seat < decks.Count; seat++)
                {
                    var seatCards = cards[seat];
                    var seatReadings = decks.Count == 1 ? result : result.ForCards(seatCards.Keys);
                    var application = GoldfishReadingApplicator.Apply(decks[seat], seatReadings, table: decks.Count > 1);
                    importWarnings.AddRange(application.Warnings);
                    foreach (var reading in application.AcceptedReadings)
                    {
                        accepted.TryAdd(reading, seatCards[reading.Card]);
                    }
                }

                warnings.AddRange(decks.Count == 1 ? importWarnings : importWarnings.Distinct());
                if (decks.Count > 1)
                {
                    warnings.AddRange(result.Readings.Select(reading => reading.Card).Distinct(StringComparer.OrdinalIgnoreCase)
                        .Where(name => !cards.Any(seatCards => seatCards.ContainsKey(name)))
                        .Select(name => $"{name}: card is not in any deck."));
                }

                imported.AddRange(result.Readings.Where(accepted.ContainsKey)
                    .Select(reading => new Entry(reading, entries[reading.EntryIndex].Clone(), accepted[reading])));
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                throw new AgentToolInputException($"Invalid AI card readings in {importPath}: {exception.Message}");
            }
        }

        string? original = null;
        bool writable = true;
        Entry[] saved = [];
        try
        {
            original = await ReadBoundedAsync(_path, cancellationToken).ConfigureAwait(false);
            saved = ReadSaved(original, warnings);
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (Exception exception) when (IsFileError(exception))
        {
            writable = false;
            warnings.Add($"Saved AI card readings were ignored: {exception.Message}");
            if (importPath is not null)
            {
                warnings.Add("New AI card readings were not saved.");
            }
        }

        var merged = saved.ToDictionary(entry => entry.Key);
        var updatedCards = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in imported)
        {
            if (entry.Reading.Outcome == GoldfishReadingOutcome.Approximate &&
                merged.TryGetValue(entry.Key, out Entry? previous) && previous.Reading.IsExact &&
                cards.Any(seat => MatchesCurrentText(previous, seat)))
            {
                warnings.Add($"{entry.Reading.Card}: kept the saved exact reading for \"{entry.Reading.Line}\".");
                continue;
            }

            merged[entry.Key] = entry;
            updatedCards.Add(entry.Reading.Card);
        }

        foreach (var entry in saved.Where(entry => cards.Any(seat => seat.ContainsKey(entry.Reading.Card))
            && !cards.Any(seat => MatchesCurrentText(entry, seat))))
        {
            if (writable && updatedCards.Contains(entry.Reading.Card))
            {
                // A replacement with the same key may already have overwritten this stale entry.
                if (merged[entry.Key] == entry)
                {
                    merged.Remove(entry.Key);
                }

                warnings.Add($"{entry.Reading.Card}: saved AI card reading is stale because its Oracle text changed. Removed the reading.");
            }
            else
            {
                warnings.Add($"{entry.Reading.Card}: saved AI card reading is stale because its Oracle text changed.");
            }
        }

        string? newContents = null;
        if (writable && updatedCards.Count > 0)
        {
            try
            {
                RequireValid(ReadingsJson(merged.Values.Select(entry => entry.Json)));
                newContents = "[" + string.Join(",", merged.Values.Select(entry =>
                    $$"""{"oracleHash":"{{entry.OracleHash}}","reading":{{entry.Json.GetRawText()}}}""")) + "]";
                CheckSize(newContents);
            }
            catch (InvalidDataException exception)
            {
                throw new AgentToolInputException($"Merged AI card readings are invalid: {exception.Message}");
            }
        }

        var active = cards.Select(seat => RequireValid(ReadingsJson(merged.Values
            .Where(entry => MatchesCurrentText(entry, seat)).Select(entry => entry.Json)))).ToArray();
        string? readingsHash = original is not null ? HashContents(original) : writable ? MissingReadingsHash : null;
        return new(active, newContents, original, readingsHash);

        // Checks the saved reading against the card’s current rules text.
        static bool MatchesCurrentText(Entry entry, Dictionary<string, string> seat) =>
            seat.TryGetValue(entry.Reading.Card, out string? currentHash)
            && string.Equals(entry.OracleHash, currentHash, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Persists the selected readings for reuse on later runs.</summary>
    internal async Task SaveAsync(Selection selection, List<string> warnings, CancellationToken cancellationToken)
    {
        if (selection.NewContents is not string contents)
        {
            return;
        }

        string temp = Path.Combine(dataDirectory, $".goldfish-card-readings-{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(dataDirectory);
            await using var saveLock = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            string? current = null;
            try
            {
                current = await ReadBoundedAsync(_path, cancellationToken).ConfigureAwait(false);
            }
            catch (FileNotFoundException) { }

            if (!string.Equals(current, selection.OriginalContents, StringComparison.Ordinal))
            {
                warnings.Add("New AI card readings were not saved because the saved file changed during the run.");
                return;
            }

            try
            {
                await File.WriteAllTextAsync(temp, contents, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temp, _path, overwrite: true);
            }
            finally
            {
                File.Delete(temp);
            }
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            warnings.Add($"New AI card readings were not saved: {exception.Message}");
        }
    }

    /// <summary>Loads previously saved entries for the requested cards.</summary>
    private static Entry[] ReadSaved(string json, List<string> warnings)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("$: expected an array of saved readings.");
        }

        var hashes = new List<string>();
        var nodes = new List<JsonElement>();
        foreach (var entry in document.RootElement.EnumerateArray())
        {
            int index = nodes.Count;
            if (entry.ValueKind != JsonValueKind.Object || entry.EnumerateObject().Count() != 2
                || !entry.TryGetProperty("oracleHash", out var hash) || hash.ValueKind != JsonValueKind.String
                || hash.GetString() is not { Length: 64 } value || !value.All(Uri.IsHexDigit)
                || !entry.TryGetProperty("reading", out var reading))
            {
                throw new InvalidDataException($"$[{index}]: expected exactly an Oracle hash and a reading.");
            }

            hashes.Add(value);
            nodes.Add(reading);
        }

        var result = RequireValid(ReadingsJson(nodes));
        warnings.AddRange(result.Warnings);
        return result.Readings.Select(reading => new Entry(reading, nodes[reading.EntryIndex].Clone(), hashes[reading.EntryIndex])).ToArray();
    }

    /// <summary>Serializes the selected entries in the simulator’s readings format.</summary>
    private static string ReadingsJson(IEnumerable<JsonElement> nodes) => "[" + string.Join(",", nodes.Select(node => node.GetRawText())) + "]";

    /// <summary>Rejects readings that fail validation before they can affect play.</summary>
    private static GoldfishReadingResult RequireValid(string json)
    {
        var result = GoldfishReadingReader.Read(json);
        return result.Errors.Count == 0 ? result : throw new InvalidDataException(string.Join(Environment.NewLine, result.Errors));
    }

    /// <summary>Computes the content digest used for comparisons between runs.</summary>
    private static string HashContents(string contents) => AgentHash.Sha256(Encoding.UTF8.GetBytes(contents));

    /// <summary>Reads a file within the size limit for imported rules.</summary>
    private static async Task<string> ReadBoundedAsync(string path, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true));
        char[] buffer = new char[GoldfishReadingReader.MaxCharacters + 1];
        int length = await reader.ReadBlockAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
        string contents = new(buffer, 0, length);
        CheckSize(contents);
        return contents;
    }

    /// <summary>Rejects oversized reading files before parsing.</summary>
    private static void CheckSize(string json)
    {
        if (json.Length > GoldfishReadingReader.MaxCharacters)
        {
            throw new InvalidDataException("$: expected at most 200,000 characters of JSON.");
        }
    }

    /// <summary>Identifies file access failures that can be reported to the caller.</summary>
    private static bool IsFileError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException or InvalidOperationException;
}
