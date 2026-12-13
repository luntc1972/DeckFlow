using Npgsql;

namespace DeckFlow.Core.Tests.Storage;

/// <summary>Creates PostgreSQL exceptions for retry tests.</summary>
internal static class PostgresTestErrors
{
    /// <summary>Creates an exception with the specified SQL state.</summary>
    /// <param name="sqlState">The SQL state to report.</param>
    /// <returns>A PostgreSQL exception with the requested SQL state.</returns>
    internal static PostgresException Create(string sqlState) => new("test", "ERROR", "ERROR", sqlState);
}
