using System.Data.Common;
using Dapper;
using DeckFlow.Core.Storage;
using Microsoft.Extensions.Options;

namespace DeckFlow.Web.Services.Harvest;

/// <inheritdoc />
public sealed class BoardRoleSummaryScheduleStore : IBoardRoleSummaryScheduleStore
{
    private const string PostgresCreateTableSql = """
        CREATE TABLE IF NOT EXISTS board_role_summary_schedule (
            id INT PRIMARY KEY CHECK (id = 1),
            enabled BOOLEAN NOT NULL DEFAULT FALSE,
            utc_hour INT NOT NULL DEFAULT 3 CHECK (utc_hour BETWEEN 0 AND 23),
            effective_from_utc TIMESTAMPTZ NULL,
            updated_utc TIMESTAMPTZ NOT NULL);
        """;
    private const string SqliteCreateTableSql = """
        CREATE TABLE IF NOT EXISTS board_role_summary_schedule (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            enabled INTEGER NOT NULL DEFAULT 0,
            utc_hour INTEGER NOT NULL DEFAULT 3 CHECK (utc_hour BETWEEN 0 AND 23),
            effective_from_utc TEXT NULL,
            updated_utc TEXT NOT NULL);
        """;
    private const string SeedSql = """
        INSERT INTO board_role_summary_schedule (id, enabled, utc_hour, updated_utc)
        SELECT 1, @enabled, @utcHour, @now
        WHERE NOT EXISTS (SELECT 1 FROM board_role_summary_schedule WHERE id = 1)
        ON CONFLICT (id) DO NOTHING;
        """;
    private const string SaveSql = """
        UPDATE board_role_summary_schedule
        SET effective_from_utc = CASE
                WHEN @enabled AND (NOT enabled OR utc_hour <> @utcHour) THEN @now
                ELSE effective_from_utc
            END,
            enabled = @enabled,
            utc_hour = @utcHour,
            updated_utc = @now
        WHERE id = 1;
        """;
    private const string GetSql = """
        SELECT enabled AS "Enabled", utc_hour AS "UtcHour",
               effective_from_utc AS "EffectiveFromUtc", updated_utc AS "UpdatedUtc"
        FROM board_role_summary_schedule WHERE id = 1;
        """;
    private readonly RelationalDatabaseConnection _connection;
    private readonly BoardRoleSummaryScheduleOptions _options;
    private readonly SemaphoreSlim _schemaGate = new(1, 1);
    private volatile bool _schemaReady;

    /// <summary>Creates the DI store against shared harvest-state storage.</summary>
    public BoardRoleSummaryScheduleStore(IWebHostEnvironment environment, IOptions<BoardRoleSummaryScheduleOptions> options)
        : this(DeckFlowDatabaseConnectionFactory.CreateHarvestStateConnection(environment), options.Value) { }

    /// <summary>Creates the store for the supplied database and initial schedule.</summary>
    public BoardRoleSummaryScheduleStore(RelationalDatabaseConnection connection, BoardRoleSummaryScheduleOptions options)
    {
        _connection = connection;
        _options = options;
        if (!_connection.IsPostgres)
        {
            var directory = Path.GetDirectoryName(_connection.ExtractSqlitePath());
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        }
    }

    /// <inheritdoc />
    public async Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
    {
        if (_schemaReady) return;
        await _schemaGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_schemaReady) return;
            await using var connection = await _connection.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            var createSql = _connection.IsPostgres ? PostgresCreateTableSql : SqliteCreateTableSql;
            await connection.ExecuteAsync(new CommandDefinition(createSql, cancellationToken: cancellationToken)).ConfigureAwait(false);
            await SeedInitialScheduleAsync(connection, cancellationToken).ConfigureAwait(false);
            _schemaReady = true;
        }
        finally { _schemaGate.Release(); }
    }

    private async Task SeedInitialScheduleAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        if (_options.UtcHour is >= 0 and <= 23)
        {
            await connection.ExecuteAsync(new CommandDefinition(SeedSql,
                new { enabled = _options.Enabled, utcHour = _options.UtcHour, now = DateTimeOffset.UtcNow },
                cancellationToken: cancellationToken)).ConfigureAwait(false);
            return;
        }

        const string existingRowSql = "SELECT id FROM board_role_summary_schedule WHERE id = 1";
        if (await connection.ExecuteScalarAsync<int?>(new CommandDefinition(
                existingRowSql, cancellationToken: cancellationToken)).ConfigureAwait(false) is null)
        {
            throw new InvalidOperationException("Harvest__BoardRoleSummary__UtcHour must be in the range 0-23.");
        }
    }

    /// <inheritdoc />
    public async Task<BoardRoleSummaryScheduleSnapshot> GetAsync(CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await _connection.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await connection.QuerySingleAsync<Row>(new CommandDefinition(GetSql, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return new(row.Enabled, row.UtcHour, row.EffectiveFromUtc, row.UpdatedUtc);
    }

    /// <inheritdoc />
    public async Task SaveAsync(bool enabled, int utcHour, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await _connection.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(SaveSql, new { enabled, utcHour, now = now.ToUniversalTime() },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private sealed class Row
    {
        public bool Enabled { get; set; }
        public int UtcHour { get; set; }
        public DateTimeOffset? EffectiveFromUtc { get; set; }
        public DateTimeOffset UpdatedUtc { get; set; }
    }
}
