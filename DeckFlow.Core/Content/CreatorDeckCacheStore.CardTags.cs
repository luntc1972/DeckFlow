using System.Globalization;
using System.Text.Json;
using Dapper;

namespace DeckFlow.Core.Content;

public sealed partial class CreatorDeckCacheStore
{
    private const string SqliteCreateCardTagTableSql = """
        CREATE TABLE IF NOT EXISTS creator_card_tag (
            card_name TEXT PRIMARY KEY COLLATE NOCASE,
            tags_json TEXT NOT NULL,
            fetched_utc TEXT NOT NULL
        );
        """;

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetAsync(
        IReadOnlyCollection<string> cardNames,
        DateTimeOffset freshSinceUtc,
        CancellationToken cancellationToken = default)
    {
        var tagsByName = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        if (cardNames.Count == 0)
        {
            return tagsByName;
        }

        // Why: SQLite NOCASE only folds ASCII, and card names can include accented letters.
        var names = JsonSerializer.Serialize(cardNames.Select(name => name.ToUpperInvariant()));
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        // Why: a crawl can exceed SQLite's parameter limit for a list of individual names.
        var rows = await connection.QueryAsync<(string CardName, string TagsJson)>(new CommandDefinition(
            """
            SELECT card_name, tags_json
            FROM creator_card_tag
            WHERE card_name IN (SELECT value FROM json_each(@Names))
              AND fetched_utc >= @FreshSinceUtc;
            """,
            new { Names = names, FreshSinceUtc = ToStoredTimestamp(freshSinceUtc) },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        foreach (var (cardName, tagsJson) in rows)
        {
            if (JsonSerializer.Deserialize<string[]>(tagsJson) is { Length: > 0 } tags)
            {
                tagsByName[cardName] = tags;
            }
        }

        return tagsByName;
    }

    /// <inheritdoc />
    public async Task<int> CountFetchedSinceAsync(DateTimeOffset sinceUtc, CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM creator_card_tag WHERE fetched_utc >= @SinceUtc;",
            new { SinceUtc = ToStoredTimestamp(sinceUtc) },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task SaveAsync(
        string cardName,
        IReadOnlyList<string> tags,
        DateTimeOffset fetchedUtc,
        CancellationToken cancellationToken = default)
    {
        if (tags.Count == 0)
        {
            return;
        }

        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO creator_card_tag (card_name, tags_json, fetched_utc)
            VALUES (@CardName, @TagsJson, @FetchedUtc)
            ON CONFLICT(card_name) DO UPDATE SET
                tags_json = excluded.tags_json,
                fetched_utc = excluded.fetched_utc;
            """,
            new
            {
                CardName = cardName.ToUpperInvariant(),
                TagsJson = JsonSerializer.Serialize(tags),
                FetchedUtc = ToStoredTimestamp(fetchedUtc)
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private static string ToStoredTimestamp(DateTimeOffset value) => value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
}
