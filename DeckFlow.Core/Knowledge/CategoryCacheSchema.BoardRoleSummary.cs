using System.Data.Common;
using Dapper;

namespace DeckFlow.Core.Knowledge;

internal sealed partial class CategoryCacheSchema
{
    private static Task CreateBoardRoleSummaryTablesAsync(DbConnection connection, CancellationToken cancellationToken)
        => connection.ExecuteAsync(new CommandDefinition("""
            CREATE TABLE IF NOT EXISTS board_role_summary_roles (
                generation UUID NOT NULL,
                card_id INTEGER NOT NULL,
                board TEXT NOT NULL,
                category TEXT COLLATE "C" NOT NULL,
                decks BIGINT NOT NULL CHECK (decks > 0),
                PRIMARY KEY (generation, card_id, board, category)
            );
            CREATE TABLE IF NOT EXISTS board_role_summary_presence (
                generation UUID NOT NULL,
                card_id INTEGER NOT NULL,
                board TEXT NOT NULL,
                decks BIGINT NOT NULL CHECK (decks > 0),
                PRIMARY KEY (generation, card_id, board)
            );
            CREATE TABLE IF NOT EXISTS board_role_summary_current (
                singleton BOOLEAN PRIMARY KEY CHECK (singleton),
                generation UUID NOT NULL
            );
            CREATE TABLE IF NOT EXISTS board_role_summary_builds (
                build_id UUID PRIMARY KEY,
                maintenance_run_id UUID NULL,
                started_utc TIMESTAMPTZ NOT NULL,
                ended_utc TIMESTAMPTZ NOT NULL,
                status TEXT NOT NULL CHECK (status IN ('Succeeded', 'Failed', 'Cancelled', 'Rejected')),
                role_rows BIGINT NOT NULL,
                presence_rows BIGINT NOT NULL,
                ranges_done INTEGER NOT NULL,
                ranges_total INTEGER NOT NULL,
                error_text TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_board_role_summary_builds_ended
                ON board_role_summary_builds (ended_utc DESC, build_id DESC);
            CREATE INDEX IF NOT EXISTS ix_board_role_summary_builds_succeeded_run
                ON board_role_summary_builds (maintenance_run_id) WHERE status = 'Succeeded';
            CREATE INDEX IF NOT EXISTS ix_board_role_summary_builds_succeeded_ended
                ON board_role_summary_builds (ended_utc DESC) WHERE status = 'Succeeded';
            """, cancellationToken: cancellationToken));
}
