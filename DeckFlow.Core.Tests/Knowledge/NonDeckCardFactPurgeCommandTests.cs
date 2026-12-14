using System.CommandLine;
using System.Text.Json;
using Dapper;
using DeckFlow.CLI;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Knowledge;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace DeckFlow.Core.Tests.Knowledge;

public sealed partial class NonDeckCardFactPurgeTests
{
    /// <summary>Rejects both flag and environment connection strings with an explicit SQLite path.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CliRejectsSqliteAndConnectionString(bool useEnvironment)
    {
        const string secret = "Host=example.invalid;Database=purge;Username=test;Password=secret";
        string[] args = useEnvironment
            ? ["--db", "purge.db"]
            : ["--db", "purge.db", "--connection-string", secret];

        var result = await InvokePurgeAsync(args, useEnvironment ? secret : null);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("--db", result.Error);
        Assert.Contains("--connection-string", result.Error);
        Assert.DoesNotContain(secret, result.Output + result.Error);
    }

    /// <summary>Validates mode and target options before opening a database.</summary>
    [Theory]
    [InlineData("--apply", "--expect-report")]
    [InlineData("--expect-report", "--apply")]
    [InlineData("--dry-run", "--db")]
    public async Task CliRejectsIncompleteOptions(string option, string expectedError)
    {
        string[] args = option == "--expect-report" ? [option, "dry-run.json"] : [option];
        var result = await InvokePurgeAsync(args);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(expectedError, result.Error);
    }

    /// <summary>Requires an explicit Postgres provider for the shared connection-string variable.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("Sqlite")]
    [InlineData("unsupported")]
    public async Task CliRejectsNonPostgresEnvironmentProvider(string? provider)
    {
        const string secret = "Host=example.invalid;Database=purge;Username=test;Password=secret";
        var result = await InvokePurgeAsync([], secret, provider);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("DECKFLOW_DATABASE_PROVIDER=Postgres", result.Error);
        Assert.DoesNotContain(secret, result.Output + result.Error);
    }

    /// <summary>Rolls back the default CLI dry run and writes a report for SQLite.</summary>
    [Fact]
    public Task CliSqliteDryRun() => WithDatabaseAsync(false, async (connection, info, directory) =>
    {
        var fixture = await SeedPurgeAsync(connection, info);
        LoadLists(directory);
        var reportPath = Path.Combine(directory, "dry-run.json");
        var databasePath = new SqliteConnectionStringBuilder(info.ConnectionString).DataSource;

        var result = await InvokePurgeAsync(["--db", databasePath, "--lists-dir", directory, "--report", reportPath]);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("SQLite", result.Output);
        Assert.Contains(databasePath, result.Output);
        Assert.Contains("no other writer", result.Output);
        await VerifyCliDryRunAsync(reportPath, result.Output, fixture.TokenId);
        Assert.True(await CountFactsAsync(connection, "card_category_observations", fixture.TokenId) > 0);
    });

    /// <summary>Lists a visible client, refuses apply, and honors the explicit override.</summary>
    [CreatorSuppressionPostgresFact]
    public Task CliPostgresDryRunAndSessionOverride() => WithDatabaseAsync(true, async (connection, info, directory) =>
    {
        var blockerPid = await connection.ExecuteScalarAsync<int>("SELECT pg_backend_pid();");
        var fixture = await SeedPurgeAsync(connection, info);
        LoadLists(directory);
        var expectedPath = Path.Combine(directory, "dry-run.json");
        var appliedPath = Path.Combine(directory, "applied.json");
        var builder = new NpgsqlConnectionStringBuilder(info.ConnectionString);

        var dryRun = await InvokePurgeAsync(
            ["--lists-dir", directory, "--report", expectedPath, "--allow-other-connections",
                "--connection-string", "not a connection string"], info.ConnectionString);
        Assert.Equal(0, dryRun.ExitCode);
        Assert.Contains("Postgres", dryRun.Output);
        Assert.Contains(builder.Host!, dryRun.Output);
        Assert.Contains(builder.Database ?? builder.Username!, dryRun.Output);
        Assert.DoesNotContain(info.ConnectionString, dryRun.Output + dryRun.Error);
        Assert.Matches($"pid={blockerPid} [^\\r\\n]*backend_type=client backend", dryRun.Output);
        await VerifyCliDryRunAsync(expectedPath, dryRun.Output, fixture.TokenId);

        string[] applyArgs = ["--apply", "--expect-report", expectedPath, "--lists-dir", directory, "--report", appliedPath];
        var refused = await InvokePurgeAsync(applyArgs, info.ConnectionString);
        Assert.NotEqual(0, refused.ExitCode);
        Assert.Matches($"pid={blockerPid} [^\\r\\n]*backend_type=client backend", refused.Output);
        Assert.Contains("--allow-other-connections", refused.Error);
        Assert.False(File.Exists(appliedPath));
        Assert.True(await CountFactsAsync(connection, "card_category_observations", fixture.TokenId) > 0);

        var applied = await InvokePurgeAsync([.. applyArgs, "--allow-other-connections"], info.ConnectionString);
        Assert.Equal(0, applied.ExitCode);
        Assert.Contains("APPLIED", applied.Output);
        Assert.True(File.Exists(appliedPath));
        Assert.Equal(0, await CountFactsAsync(connection, "card_category_observations", fixture.TokenId));
    });

    /// <summary>Refuses apply when PostgreSQL masks another role's backend type.</summary>
    [CreatorSuppressionPostgresFact]
    public Task CliPostgresRefusesMaskedSession() => WithDatabaseAsync(true, async (connection, info, directory) =>
    {
        var blockerPid = await connection.ExecuteScalarAsync<int>("SELECT pg_backend_pid();");
        var fixture = await SeedPurgeAsync(connection, info);
        LoadLists(directory);
        var expectedPath = Path.Combine(directory, "dry-run.json");
        var appliedPath = Path.Combine(directory, "applied.json");
        var dryRun = await InvokePurgeAsync(
            ["--connection-string", info.ConnectionString, "--lists-dir", directory, "--report", expectedPath,
                "--allow-other-connections"]);
        Assert.Equal(0, dryRun.ExitCode);

        var role = $"purge_test_{Guid.NewGuid():N}";
        var password = Guid.NewGuid().ToString("N");
        await connection.ExecuteAsync($"CREATE ROLE {role} LOGIN PASSWORD '{password}';");
        try
        {
            var restricted = new NpgsqlConnectionStringBuilder(info.ConnectionString)
            {
                Username = role,
                Password = password,
                SearchPath = "public",
                Pooling = false
            };

            var refused = await InvokePurgeAsync(
                ["--apply", "--expect-report", expectedPath, "--lists-dir", directory, "--report", appliedPath],
                restricted.ConnectionString);

            Assert.NotEqual(0, refused.ExitCode);
            Assert.Matches($"pid={blockerPid} [^\\r\\n]*backend_type=<null>", refused.Output);
            Assert.Contains("--allow-other-connections", refused.Error);
            Assert.DoesNotContain(password, refused.Output + refused.Error);
            Assert.False(File.Exists(appliedPath));
            Assert.True(await CountFactsAsync(connection, "card_category_observations", fixture.TokenId) > 0);
        }
        finally
        {
            await connection.ExecuteAsync($"DROP ROLE {role};");
        }
    });

    private static async Task VerifyCliDryRunAsync(string reportPath, string output, long tokenId)
    {
        Assert.Contains("DRY RUN ROLLED BACK", output);
        Assert.Contains(reportPath, output);
        var report = JsonSerializer.Deserialize<NonDeckCardFactPurgeReport>(await File.ReadAllTextAsync(reportPath));
        Assert.NotNull(report);
        Assert.Equal(tokenId, Assert.Single(report.EligibleCardIds));
        Assert.Contains(report.TableCounts, pair => pair.Value.Deleted > 0);
    }

    private static async Task<(int ExitCode, string Output, string Error)> InvokePurgeAsync(
        string[] args, string? connectionString = null, string? provider = "Postgres")
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var root = new RootCommand();
        root.AddCommand(NonDeckCardFactPurgeCommand.Create(
            name => name switch
            {
                "DECKFLOW_DATABASE_CONNECTION_STRING" => connectionString,
                "DECKFLOW_DATABASE_PROVIDER" => provider,
                _ => null
            }, output, error));

        var exitCode = await AgentToolCommandLine.InvokeAsync(root, ["purge-non-deck-card-facts", .. args]);
        return (exitCode, output.ToString(), error.ToString());
    }
}
