using System.Text.Json;

namespace DeckFlow.Core.OracleTags;

/// <summary>Reads and writes compact oracle-tag card index snapshots.</summary>
public static class OracleTagCardIndexJson
{
    private const int SchemaVersion = 1;
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Serializes full card names and a shared table of normalized tag labels.</summary>
    public static string Serialize(OracleTagCardIndex index)
    {
        var tags = OracleTagCardIndex.SortTags(index.Cards.Values.SelectMany(labels => labels));
        var positions = tags.Select((tag, position) => (tag, position))
            .ToDictionary(entry => entry.tag, entry => entry.position, StringComparer.OrdinalIgnoreCase);
        return JsonSerializer.Serialize(new Snapshot(SchemaVersion, index.GeneratedAtUtc, index.SourceUpdatedAt,
            tags.ToArray(), index.Cards.OrderBy(card => card.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(card => card.Key, card => card.Value.Select(label => positions[label]).ToArray())), Options);
    }

    /// <summary>Loads a snapshot and derives its face-name aliases when successful.</summary>
    public static OracleTagCardIndexLoadStatus Load(string path, out OracleTagCardIndex? index)
    {
        index = null;
        try
        {
            using var stream = File.OpenRead(path);
            var snapshot = JsonSerializer.Deserialize<Snapshot>(stream, Options);
            if (snapshot is null || snapshot.SchemaVersion != SchemaVersion
                || snapshot.GeneratedAtUtc is not { } generatedAtUtc
                || snapshot.Tags is null || snapshot.Tags.Any(string.IsNullOrWhiteSpace)
                || string.IsNullOrWhiteSpace(snapshot.SourceUpdatedAt) || snapshot.Cards is null)
                return OracleTagCardIndexLoadStatus.Invalid;

            // Increasing positions preserve tag order only when the shared label table is sorted and distinct.
            for (int i = 1; i < snapshot.Tags.Length; i++)
            {
                if (StringComparer.OrdinalIgnoreCase.Compare(snapshot.Tags[i - 1], snapshot.Tags[i]) >= 0)
                    return OracleTagCardIndexLoadStatus.Invalid;
            }

            var cards = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, positions) in snapshot.Cards)
            {
                if (string.IsNullOrWhiteSpace(name) || positions is null)
                    return OracleTagCardIndexLoadStatus.Invalid;

                var tags = new string[positions.Length];
                int previousPosition = -1;
                for (int i = 0; i < positions.Length; i++)
                {
                    int position = positions[i];
                    if (position <= previousPosition || position >= snapshot.Tags.Length)
                        return OracleTagCardIndexLoadStatus.Invalid;

                    tags[i] = snapshot.Tags[position];
                    previousPosition = position;
                }

                if (!cards.TryAdd(name, Array.AsReadOnly(tags)))
                    return OracleTagCardIndexLoadStatus.Invalid;
            }

            index = new OracleTagCardIndex(cards, generatedAtUtc, snapshot.SourceUpdatedAt);
            return OracleTagCardIndexLoadStatus.Ok;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return OracleTagCardIndexLoadStatus.Missing;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return OracleTagCardIndexLoadStatus.Invalid;
        }
    }

    private sealed record Snapshot(int SchemaVersion, DateTimeOffset? GeneratedAtUtc, string SourceUpdatedAt,
        string[] Tags, Dictionary<string, int[]> Cards);
}
