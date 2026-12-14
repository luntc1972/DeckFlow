using DeckFlow.Core.Content;
using Microsoft.Data.Sqlite;

namespace DeckFlow.Core.Tests;

public sealed class CreatorAccountNamesTests
{
    [Fact]
    public async Task CreatorAccountNames_FoldsAsciiOnly()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        await AssertComparisonAsync(connection, "Alice", "alice", expected: true);
        await AssertComparisonAsync(connection, "Élodie", "élodie", expected: false);
        Assert.Equal(
            CreatorAccountNames.Comparer.GetHashCode("Alice"),
            CreatorAccountNames.Comparer.GetHashCode("alice"));
    }

    private static async Task AssertComparisonAsync(
        SqliteConnection connection,
        string left,
        string right,
        bool expected,
        CancellationToken cancellationToken = default)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT @left = @right COLLATE NOCASE;";
        command.Parameters.AddWithValue("@left", left);
        command.Parameters.AddWithValue("@right", right);

        Assert.Equal(expected ? 1L : 0L, await command.ExecuteScalarAsync(cancellationToken));
        Assert.Equal(expected, CreatorAccountNames.Equals(left, right));
        Assert.Equal(expected, CreatorAccountNames.Comparer.Equals(left, right));
        Assert.Equal(expected, CreatorAccountNames.Comparer.Compare(left, right) == 0);
    }
}
