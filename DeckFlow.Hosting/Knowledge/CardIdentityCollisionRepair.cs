using System.Data.Common;
using Dapper;

namespace DeckFlow.Core.Knowledge;

/// <summary>Previews and re-queues stored live decks affected by card identity collisions.</summary>
public sealed class CardIdentityCollisionRepair
{
    private const int IdBatchSize = 500;
    private const string EligibleQueueState = "q.processed = 1 AND q.skipped = 0 AND q.retention_core_hash IS NULL";
    private const string LiveSource = "substr(s.source, 1, length(@livePrefix)) = @livePrefix";
    private readonly string _specValues;
    private readonly DynamicParameters _specParameters;
    private readonly bool _isPostgres;

    /// <summary>Loads the shipped collision spec for the specified database provider.</summary>
    public CardIdentityCollisionRepair(bool isPostgres)
    {
        _isPostgres = isPostgres;
        var path = Path.Combine(AppContext.BaseDirectory, "Knowledge", "Data", "card-identity-collisions.txt");
        var values = new List<string>();
        _specParameters = new DynamicParameters(new { livePrefix = CardCategoryRepository.ArchidektLiveSourcePrefix });
        foreach (var line in File.ReadLines(path))
        {
            var names = line.Split('|');
            if (names.Length < 2 || names.Any(string.IsNullOrWhiteSpace))
            {
                throw new InvalidDataException($"Invalid collision spec row in {path}.");
            }

            foreach (var name in names.Skip(1))
            {
                var index = values.Count;
                values.Add($"(@key{index}, @name{index})");
                _specParameters.Add($"key{index}", names[0]);
                _specParameters.Add($"name{index}", name);
            }
        }

        if (values.Count == 0)
        {
            throw new InvalidDataException($"Empty collision spec: {path}.");
        }

        _specValues = string.Join(", ", values);
    }

    private string MatchesSql => $"""
        WITH real_names(card_key, real_name) AS (VALUES {_specValues}),
        matching AS (
            SELECT s.deck_queue_id, c.normalized_card_name AS card_key, o.board
            FROM cards c
            JOIN card_category_observations o ON o.card_id = c.id
            JOIN sources s ON s.id = o.source_id
            WHERE {LiveSource}
              AND c.normalized_card_name IN (SELECT card_key FROM real_names)
              AND NOT EXISTS (
                SELECT 1 FROM real_names r WHERE r.card_key = c.normalized_card_name
                  AND lower({NameForComparison("r.real_name")}) = lower({NameForComparison("o.card_name")})
              )
        )
        """;

    // The spec names are ASCII. Use the same case folding under any Postgres database locale.
    private string NameForComparison(string column) => _isPostgres ? $"{column} COLLATE \"C\"" : column;

    /// <summary>Counts distinct matching decks by key, board and queue state without writing.</summary>
    public async Task<IReadOnlyList<CardIdentityCollisionCount>> PreviewAsync(
        DbConnection connection, CancellationToken cancellationToken = default)
    {
        var rows = await connection.QueryAsync<(string CardKey, string Board, long Eligible, long Pending, long Skipped, string? SkipReason)>(
            new CommandDefinition(
                $"""
                {MatchesSql}
                SELECT m.card_key AS CardKey, m.board AS Board,
                       COUNT(DISTINCT CASE WHEN {EligibleQueueState} THEN q.id END) AS Eligible,
                       COUNT(DISTINCT CASE WHEN q.processed = 0 AND q.skipped = 0 THEN q.id END) AS Pending,
                       COUNT(DISTINCT CASE WHEN q.skipped = 1 THEN q.id END) AS Skipped,
                       CASE WHEN q.skipped = 1 THEN q.skip_reason END AS SkipReason
                FROM matching m JOIN deck_queue q ON q.id = m.deck_queue_id
                GROUP BY m.card_key, m.board, CASE WHEN q.skipped = 1 THEN q.skip_reason END
                ORDER BY m.card_key, m.board, CASE WHEN q.skipped = 1 THEN q.skip_reason END;
                """, new DynamicParameters(_specParameters),
                    commandTimeout: DeckQueueRepository.MaintenanceCommandTimeoutSeconds,
                    cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.Select(row => new CardIdentityCollisionCount(
            row.CardKey, row.Board, row.Eligible, row.Pending, row.Skipped, row.SkipReason)).ToArray();
    }

    /// <summary>Re-queues eligible decks and stages their report before committing the transaction.</summary>
    public async Task<CardIdentityCollisionApplyReport> ApplyAsync(
        DbConnection connection, Func<CardIdentityCollisionApplyReport, CancellationToken, Task> stageReportAsync,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var candidates = await SelectCohortAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        var appliedUtc = DateTime.UtcNow;
        var updated = await RequeueAsync(connection, transaction, candidates, appliedUtc, cancellationToken).ConfigureAwait(false);
        var report = new CardIdentityCollisionApplyReport(appliedUtc, updated);
        await stageReportAsync(report, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return report;
    }

    internal async Task<IReadOnlyList<CohortDeck>> SelectCohortAsync(
        DbConnection connection, DbTransaction? transaction, CancellationToken cancellationToken)
    {
        return (await connection.QueryAsync<CohortDeck>(new CommandDefinition(
            $"""
            {MatchesSql}
            SELECT DISTINCT q.id AS DeckQueueId, q.commander_name AS CommanderName
            FROM matching m JOIN deck_queue q ON q.id = m.deck_queue_id
            WHERE {EligibleQueueState}
            ORDER BY q.id;
            """, new DynamicParameters(_specParameters), transaction,
                commandTimeout: DeckQueueRepository.MaintenanceCommandTimeoutSeconds,
                cancellationToken: cancellationToken))
            .ConfigureAwait(false)).AsList();
    }

    internal async Task<IReadOnlyList<long>> RequeueAsync(
        DbConnection connection, DbTransaction transaction, IReadOnlyList<CohortDeck> candidates, DateTime appliedUtc,
        CancellationToken cancellationToken)
    {
        var updated = new List<CohortDeck>();
        var membership = _isPostgres ? "= ANY(@ids)" : "IN @ids";
        foreach (var ids in candidates.Select(deck => deck.DeckQueueId).Chunk(IdBatchSize))
        {
            updated.AddRange(await connection.QueryAsync<CohortDeck>(new CommandDefinition(
                $"""
                UPDATE deck_queue AS q
                SET processed = 0, skipped = 0, transient_failure_count = 0, skip_reason = NULL,
                    refresh_requested_utc = @appliedUtc, content_hash = NULL
                WHERE q.id {membership} AND {EligibleQueueState}
                RETURNING id AS DeckQueueId, commander_name AS CommanderName;
                """, new { ids, appliedUtc }, transaction,
                    commandTimeout: DeckQueueRepository.MaintenanceCommandTimeoutSeconds,
                    cancellationToken: cancellationToken)).ConfigureAwait(false));
        }

        // Why: a commander rename between selection and update affects both summary names, just as in Refetch.
        var commanderNames = candidates.Concat(updated).Select(deck => deck.CommanderName);
        await DeckQueueRepository.RefreshCommanderSummaryAsync(
            connection, transaction, commanderNames, _isPostgres, cancellationToken).ConfigureAwait(false);
        return updated.Select(deck => deck.DeckQueueId).Order().ToArray();
    }

    /// <summary>Reads and classifies the current state of each deck recorded in an apply report.</summary>
    public async Task<IReadOnlyList<CardIdentityCollisionOutcome>> CheckOutcomeAsync(
        DbConnection connection, CardIdentityCollisionApplyReport report, CancellationToken cancellationToken = default)
    {
        var outcomes = new List<CardIdentityCollisionOutcome>();
        var membership = _isPostgres ? "= ANY(@ids)" : "IN @ids";
        foreach (var ids in report.DeckQueueIds.Chunk(IdBatchSize))
        {
            var parameters = new DynamicParameters(_specParameters);
            parameters.Add("ids", ids);
            var rows = await connection.QueryAsync<OutcomeEvidence>(new CommandDefinition(
                $"""
                {MatchesSql}
                SELECT q.id AS DeckQueueId, q.processed AS Processed, q.skipped AS Skipped, q.skip_reason AS SkipReason,
                       s.harvested_utc AS HarvestedUtc,
                       EXISTS (SELECT 1 FROM matching m WHERE m.deck_queue_id = q.id) AS HasMatch,
                       EXISTS (SELECT 1 FROM deck_category_archive_manifest a WHERE a.deck_queue_id = q.id) AS HasArchive
                FROM deck_queue q LEFT JOIN sources s ON s.deck_queue_id = q.id AND {LiveSource}
                WHERE q.id {membership};
                """, parameters,
                    commandTimeout: DeckQueueRepository.MaintenanceCommandTimeoutSeconds,
                    cancellationToken: cancellationToken)).ConfigureAwait(false);
            var byId = rows.ToLookup(row => row.DeckQueueId);
            outcomes.AddRange(ids.Select(id => new CardIdentityCollisionOutcome(id, Classify(byId[id], report.AppliedUtc))));
        }

        return outcomes;
    }

    private static string Classify(IEnumerable<OutcomeEvidence> evidence, DateTime appliedUtc)
    {
        var queue = evidence.FirstOrDefault();
        return queue switch
        {
            { Processed: 0, Skipped: 0 } => CardIdentityCollisionOutcomeClasses.Pending,
            { Skipped: 1, SkipReason: DeckSkipReasons.NotFound, HasArchive: true } => CardIdentityCollisionOutcomeClasses.ArchivedOn404,
            { Skipped: 1, SkipReason: DeckSkipReasons.NotFound } => CardIdentityCollisionOutcomeClasses.Failed,
            { Skipped: 1, SkipReason: DeckSkipReasons.WrongSize or DeckSkipReasons.NotCommanderFormat or DeckSkipReasons.NoCommander }
                => CardIdentityCollisionOutcomeClasses.EmptiedForLegality,
            { Skipped: 1 } => CardIdentityCollisionOutcomeClasses.Failed,
            { Processed: 1, Skipped: 0, HasMatch: false } when evidence.Any(row => HarvestedAfter(row.HarvestedUtc, appliedUtc))
                => CardIdentityCollisionOutcomeClasses.Repaired,
            { Processed: 1, Skipped: 0, HasMatch: false } => CardIdentityCollisionOutcomeClasses.ClearRewriteUnconfirmed,
            _ => CardIdentityCollisionOutcomeClasses.NotRepaired
        };
    }

    private static bool HarvestedAfter(DateTime? harvestedUtc, DateTime appliedUtc) =>
        harvestedUtc is { } timestamp && (timestamp.Kind == DateTimeKind.Local ? timestamp.ToUniversalTime() : timestamp) > appliedUtc;

    internal sealed class CohortDeck
    {
        public long DeckQueueId { get; set; }
        public string? CommanderName { get; set; }
    }

    private sealed class OutcomeEvidence
    {
        public long DeckQueueId { get; set; }
        public int Processed { get; set; }
        public int Skipped { get; set; }
        public string? SkipReason { get; set; }
        public DateTime? HarvestedUtc { get; set; }
        public bool HasMatch { get; set; }
        public bool HasArchive { get; set; }
    }
}
