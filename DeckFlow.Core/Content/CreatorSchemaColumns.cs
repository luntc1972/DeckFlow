using System.Data.Common;

namespace DeckFlow.Core.Content;

internal static class CreatorSchemaColumns
{
    internal static async Task TryAddColumnAsync(DbConnection connection, string alterSql, CancellationToken cancellationToken)
    {
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = alterSql;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbException exception) when (exception.Message.Contains("duplicate column", StringComparison.OrdinalIgnoreCase))
        {
            // Why: Another store instance can add the column after the schema check.
        }
    }
}
