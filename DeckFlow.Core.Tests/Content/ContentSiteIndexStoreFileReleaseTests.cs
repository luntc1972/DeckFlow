using System.Data;
using System.Data.Common;
using DeckFlow.Core.Content;
using DeckFlow.Core.Storage;
using Microsoft.Data.Sqlite;

namespace DeckFlow.Core.Tests.Content;

public sealed class ContentSiteIndexStoreFileReleaseTests
{
    [Fact]
    public async Task EnsureSchemaAsync_ReleasesSqliteFileAndDisposesTableInfoCommand()
    {
        var directory = Directory.CreateTempSubdirectory("DeckFlow-ContentSiteIndex-");
        var path = Path.Combine(directory.FullName, "content.db");
        var connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString;

        try
        {
            await using var connection = new FakeSqliteConnection(connectionString);
            await connection.OpenAsync();
            var store = new ContentSiteIndexStore(
                RelationalDatabaseConnection.FromSqlitePath(path),
                _ => Task.FromResult<DbConnection>(connection));

            await store.EnsureSchemaAsync();

            Assert.Equal(ConnectionState.Closed, connection.State);
            Assert.True(File.Exists(path));
            File.Delete(path);
            Assert.False(File.Exists(path));
            Assert.True(connection.TableInfoDisposedBeforeClose);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private sealed class FakeSqliteConnection(string connectionString) : SqliteConnection(connectionString)
    {
        private bool _closing;

        public bool TableInfoDisposedBeforeClose { get; private set; }

        public override SqliteCommand CreateCommand()
            => new FakeSqliteCommand(this) { Connection = this, CommandTimeout = DefaultTimeout };

        public override void Close()
        {
            _closing = true;
            base.Close();
        }

        private sealed class FakeSqliteCommand(FakeSqliteConnection connection) : SqliteCommand
        {
            protected override void Dispose(bool disposing)
            {
                // SQLite can dispose outstanding commands on close. Require disposal by the store.
                if (disposing && !connection._closing && CommandText == "PRAGMA table_info(content_site_index);")
                {
                    connection.TableInfoDisposedBeforeClose = true;
                }

                base.Dispose(disposing);
            }
        }
    }
}
