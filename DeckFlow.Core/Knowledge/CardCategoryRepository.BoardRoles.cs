using Dapper;
using DeckFlow.Core.Normalization;
using DeckFlow.Core.Reporting;

namespace DeckFlow.Core.Knowledge;

internal sealed partial class CardCategoryRepository
{
    private static readonly string[] BoardRoleAliasKeys = CategoryCanonicalizer.Aliases.Keys
        .Select(alias => alias.ToLowerInvariant()).ToArray();
    private static readonly string[] BoardRoleAliasValues = CategoryCanonicalizer.Aliases.Keys
        .Select(CategoryCanonicalizer.CanonicalKey).ToArray();
    private static readonly string[] BoardRoleGenericLabels = CategoryFilter.GenericCategories
        .Select(label => label.ToLowerInvariant()).ToArray();
    private static readonly string BoardRoleWhitespace = string.Concat(Enumerable.Range(0, char.MaxValue + 1)
        .Select(codePoint => (char)codePoint).Where(char.IsWhiteSpace));

    internal int BoardRolesBatchCommandTimeoutSeconds { get; set; } = 3;

    internal Task<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>> GetBoardRolesForNamesAsync(
        IReadOnlyCollection<string> cardNames,
        string board,
        CategoryLookupOptions? options,
        CancellationToken cancellationToken = default)
        => ReadBoardRolesForNamesAsync(cardNames, board, options, useLivePostgresOracle: false, cancellationToken);

    internal Task<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>> GetLivePostgresBoardRolesForTestsAsync(
        IReadOnlyCollection<string> cardNames,
        string board,
        CategoryLookupOptions? options,
        CancellationToken cancellationToken = default)
    {
        RequirePostgresBoardRoleSummary();
        return ReadBoardRolesForNamesAsync(cardNames, board, options, useLivePostgresOracle: true, cancellationToken);
    }

    private async Task<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>> ReadBoardRolesForNamesAsync(
        IReadOnlyCollection<string> cardNames,
        string board,
        CategoryLookupOptions? options,
        bool useLivePostgresOracle,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cardNames);
        ArgumentException.ThrowIfNullOrWhiteSpace(board);
        options ??= CategoryLookupOptions.CutLabMeaningful;
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MinimumDistinctDecks, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaximumRolesPerCard, 1);
        if (!(options.MinimumRoleShare >= 0 && options.MinimumRoleShare <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(options.MinimumRoleShare));
        }

        var requestedNames = cardNames.Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var result = new Dictionary<string, IReadOnlyList<BoardCategoryRole>>(StringComparer.OrdinalIgnoreCase);
        if (requestedNames.Length == 0)
        {
            return result;
        }

        await _schema.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = _connectionInfo.CreateConnection();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        var isPostgres = _connectionInfo.IsPostgres;
        var lookupParameters = new
        {
            normalized = requestedNames.Select(CardNormalizer.Normalize).Distinct(StringComparer.Ordinal).ToArray(),
            board = NormalizeBoard(board),
            options.MinimumDistinctDecks,
            options.MinimumRoleShare,
            options.MaximumRolesPerCard
        };
        object parameters = lookupParameters;
        if (useLivePostgresOracle)
        {
            var oracleParameters = new DynamicParameters(lookupParameters);
            oracleParameters.AddDynamicParams(BoardRoleEligibilityParameters);
            parameters = oracleParameters;
        }

        var sql = isPostgres && !useLivePostgresOracle ? PostgresBoardRoleSummaryLookupSql : BuildLiveBoardRoleSql(isPostgres);
        var rows = await connection.QueryAsync<BoardRoleRow>(new CommandDefinition(
            sql,
            parameters,
            commandTimeout: isPostgres ? BoardRolesBatchCommandTimeoutSeconds : null,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        var byName = rows.GroupBy(row => row.NormalizedCardName, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => isPostgres
                    ? group.Select(row => new BoardCategoryRole(row.Category, row.DecksWithRole, row.DecksWithCard)).ToArray()
                    : SelectSqliteBoardRoles(group, options),
                StringComparer.Ordinal);

        foreach (var name in requestedNames)
        {
            result[name] = byName.GetValueOrDefault(CardNormalizer.Normalize(name)) ?? [];
        }

        return result;
    }

    private static BoardCategoryRole[] SelectSqliteBoardRoles(IEnumerable<BoardRoleRow> rows, CategoryLookupOptions options)
    {
        return rows.Where(row => row.DeckQueueId is null ||
                (CategoryFilter.IsIncluded(row.Category) && !CategoryFilter.IsJunk(row.Category)))
            .GroupBy(row => row.DeckQueueId is null ? row.Category : CategoryCanonicalizer.CanonicalKey(row.Category),
                StringComparer.Ordinal)
            .Select(group => new BoardCategoryRole(
                group.Key,
                group.Sum(row => row.DecksWithRole) +
                    group.Where(row => row.DeckQueueId is not null).Select(row => row.DeckQueueId).Distinct().LongCount(),
                group.First().DecksWithCard))
            .Where(role => role.DecksWithRole >= options.MinimumDistinctDecks && role.Share >= options.MinimumRoleShare)
            .OrderByDescending(role => role.DecksWithRole)
            .ThenBy(role => role.CanonicalRole, StringComparer.Ordinal)
            .Take(options.MaximumRolesPerCard)
            .ToArray();
    }

    private static readonly object BoardRoleEligibilityParameters = new
    {
        aliasKeys = BoardRoleAliasKeys,
        aliasValues = BoardRoleAliasValues,
        genericLabels = BoardRoleGenericLabels,
        whitespace = BoardRoleWhitespace,
        spaces = new string(' ', BoardRoleWhitespace.Length),
        CategoryFilter.MinimumLabelLength,
        CategoryFilter.MaximumLabelLength,
        CategoryFilter.MaximumLabelWords,
        CategoryFilter.JunkPunctuation,
        CategoryFilter.JunkEllipsis
    };

    private static string BuildLiveBoardRoleSql(bool isPostgres)
    {
        var membership = isPostgres ? "= ANY(@normalized)" : "IN @normalized";
        var population = $"""
            WITH requested_cards AS (
                SELECT id, normalized_card_name FROM cards WHERE normalized_card_name {membership}
            ), linked_presence AS (
                SELECT t.card_id, t.board, t.source_id, s.deck_queue_id
                FROM requested_cards c
                JOIN card_deck_totals t ON t.card_id = c.id AND t.board = @board
                JOIN sources s ON s.id = t.source_id
                WHERE s.deck_queue_id IS NOT NULL
            ), presence_counts AS (
                SELECT card_id, board, COUNT(DISTINCT deck_queue_id) AS decks
                FROM linked_presence
                GROUP BY card_id, board
                UNION ALL
                SELECT a.card_id, a.board, a.deck_count
                FROM requested_cards c
                JOIN card_deck_totals_archive a ON a.card_id = c.id AND a.board = @board
            ), presence AS (
                SELECT card_id, board, SUM(decks) AS decks
                FROM presence_counts
                GROUP BY card_id, board
            ), role_observations AS (
                SELECT p.card_id, p.board, p.deck_queue_id, o.category
                FROM linked_presence p
                JOIN card_category_observations o
                    ON o.source_id = p.source_id AND o.card_id = p.card_id AND o.board = p.board
            ), archived_roles AS (
                SELECT a.card_id, a.board, a.canonical_category AS category, a.included_deck_count AS decks
                FROM requested_cards c
                JOIN card_category_deck_archive a ON a.card_id = c.id AND a.board = @board
                WHERE a.included_deck_count > 0
            )
            """;

        return isPostgres
            ? population + "\n" + PostgresLiveRoleContributionsSql + "\n" + PostgresLiveRoleTotalsSql + "\n" + PostgresRankBoardRolesSql
            : population + "\n" + SqliteBoardRoleSql;
    }

    // Eligibility below mirrors CategoryFilter on the stored label; only canonical keys collapse whitespace.
    private const string PostgresLiveRoleContributionsSql = """
        , trimmed_labels AS (
            SELECT *, btrim(category, @whitespace) COLLATE "C" AS trimmed
            FROM role_observations
        ), normalized_labels AS (
            SELECT *, regexp_replace(translate(trimmed, @whitespace, @spaces), ' +', ' ', 'g') AS collapsed
            FROM trimmed_labels
        ), eligible_labels AS (
            SELECT card_id, board, deck_queue_id, lower(collapsed COLLATE "C") AS category_key
            FROM normalized_labels
            WHERE lower(category COLLATE "C") <> ALL(@genericLabels)
                AND length(trimmed) BETWEEN @MinimumLabelLength AND @MaximumLabelLength
                AND octet_length(convert_to(trimmed, 'UTF8')) = length(trimmed)
                AND trimmed !~ '[0-9]'
                AND length(collapsed) - length(replace(collapsed, ' ', '')) < @MaximumLabelWords
                AND translate(trimmed, @JunkPunctuation, '') = trimmed
                AND strpos(trimmed, @JunkEllipsis) = 0
                AND right(trimmed, 1) <> '.'
        ), live_role_contributions AS (
            SELECT e.card_id, e.board, COALESCE(a.canonical_key, e.category_key) AS category,
                COUNT(DISTINCT e.deck_queue_id) AS decks
            FROM eligible_labels e
            LEFT JOIN unnest(@aliasKeys, @aliasValues) AS a(alias_key, canonical_key) ON a.alias_key = e.category_key
            GROUP BY e.card_id, e.board, COALESCE(a.canonical_key, e.category_key)
        )
        """;

    private const string PostgresLiveRoleTotalsSql = """
        , role_contributions AS (
            SELECT card_id, board, category, decks FROM live_role_contributions
            UNION ALL
            SELECT card_id, board, category, decks FROM archived_roles
        ), role_totals AS (
            SELECT card_id, board, category, SUM(decks)::bigint AS decks
            FROM role_contributions
            GROUP BY card_id, board, category
        )
        """;

    private const string PostgresBoardRoleSummaryLookupSql = """
        WITH requested_cards AS (
            SELECT c.id, c.normalized_card_name, pointer.generation
            FROM cards c
            CROSS JOIN board_role_summary_current pointer
            WHERE c.normalized_card_name = ANY(@normalized)
        ), role_totals AS (
            SELECT r.card_id, r.board, r.category, r.decks
            FROM requested_cards c
            JOIN board_role_summary_roles r ON r.generation = c.generation AND r.card_id = c.id AND r.board = @board
        ), presence AS (
            SELECT p.card_id, p.board, p.decks
            FROM requested_cards c
            JOIN board_role_summary_presence p ON p.generation = c.generation AND p.card_id = c.id AND p.board = @board
        )
        """ + "\n" + PostgresRankBoardRolesSql;

    private const string PostgresRankBoardRolesSql = """
        , ranked_roles AS (
            SELECT r.card_id, r.category, r.decks AS role_decks, p.decks::bigint AS card_decks,
                ROW_NUMBER() OVER (PARTITION BY r.card_id, r.board ORDER BY r.decks DESC, r.category COLLATE "C") AS role_rank
            FROM role_totals r
            JOIN presence p ON p.card_id = r.card_id AND p.board = r.board
            WHERE r.decks >= @MinimumDistinctDecks
                AND r.decks::double precision / NULLIF(p.decks, 0)::double precision >= @MinimumRoleShare
        )
        SELECT c.normalized_card_name AS NormalizedCardName, r.category AS Category,
            r.role_decks AS DecksWithRole, r.card_decks AS DecksWithCard
        FROM ranked_roles r
        JOIN requested_cards c ON c.id = r.card_id
        WHERE r.role_rank <= @MaximumRolesPerCard
        ORDER BY r.card_id, r.role_rank;
        """;

    private const string SqliteBoardRoleSql = """
        , role_rows AS (
            SELECT card_id, board, category, deck_queue_id, 0 AS decks FROM role_observations
            UNION ALL
            SELECT card_id, board, category, NULL, decks FROM archived_roles
        )
        SELECT c.normalized_card_name AS NormalizedCardName, r.category AS Category,
            r.deck_queue_id AS DeckQueueId, r.decks AS DecksWithRole, p.decks AS DecksWithCard
        FROM role_rows r
        JOIN requested_cards c ON c.id = r.card_id
        JOIN presence p ON p.card_id = r.card_id AND p.board = r.board
        WHERE p.decks > 0;
        """;

    private sealed class BoardRoleRow
    {
        public string NormalizedCardName { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public long? DeckQueueId { get; init; }
        public long DecksWithRole { get; init; }
        public long DecksWithCard { get; init; }
    }
}
