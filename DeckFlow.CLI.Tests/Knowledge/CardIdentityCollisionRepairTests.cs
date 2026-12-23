using System.CommandLine;
using System.Data.Common;
using System.Text.Json;
using Dapper;
using DeckFlow.CLI;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Core.Storage;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace DeckFlow.Core.Tests.Knowledge;

/// <summary>Exercises collision maintenance against stored category data and the harvest queue.</summary>
public sealed class CardIdentityCollisionRepairTests
{
    /// <summary>Only processed, unskipped, retained-live matches belong to the cohort.</summary>
    [Fact]
    public Task ApplyAsync_MixedSourceAndQueueStates_RequeuesOnlyEligibleDecks() =>
        WithDatabaseAsync(VerifyCohortAsync);

    /// <summary>Both full real names and case variants are exempt from repair.</summary>
    [Fact]
    public Task ApplyAsync_NameVariants_MatchesCaseInsensitiveExactNames() =>
        WithDatabaseAsync(VerifyNamesAsync);

    /// <summary>Preview is read-only and apply writes the report and updates the queue and commander counts.</summary>
    [Fact]
    public Task InvokeAsync_PreviewThenApply_ReportsCountsAndUpdatesExactFields() =>
        WithDatabaseAsync(async database =>
        {
            var eligible = await database.SeedAsync("eligible", Entry("Goblin"), Entry("Goblin", category: "Draw"));
            await database.SeedAsync("pending", Entry("Goblin"), processed: false);
            await database.SeedAsync("skipped", Entry("Goblin"), skipReason: DeckSkipReasons.FetchFailure);
            await database.SeedAsync("not-found", Entry("Goblin"), skipReason: DeckSkipReasons.NotFound);
            await database.SeedAsync("mainboard", Entry("Goblin", "mainboard"), skipReason: DeckSkipReasons.WrongSize);
            await database.Connection.ExecuteAsync(
                "UPDATE deck_queue SET transient_failure_count = 2, skip_reason = 'old', content_hash = 'stale' WHERE id = @eligible;",
                new { eligible });
            var before = await SnapshotQueueAsync(database.Connection, eligible);
            var summaryBefore = await CommanderCountAsync(database.Connection);
            Assert.Equal(1L, summaryBefore);

            var preview = await InvokeAsync(["--db", database.Path]);
            Assert.Equal(0, preview.ExitCode);
            Assert.Contains($"Target: SQLite, database={database.Path}.", preview.Output);
            Assert.Contains("Host: local", preview.Output);
            Assert.Contains("goblin / maybeboard: eligible=1, pending=1, skipped=2 (fetch_failure=1, not_found=1)", preview.Output);
            Assert.Contains("goblin / mainboard: eligible=0, pending=0, skipped=1 (wrong_size=1)", preview.Output);
            Assert.Equal(before, await SnapshotQueueAsync(database.Connection, eligible));
            Assert.Equal(summaryBefore, await CommanderCountAsync(database.Connection));
            Assert.Empty(Directory.EnumerateFiles(database.Directory, "*.json"));

            var reportPath = Path.Combine(database.Directory, "apply.json");
            var applied = await InvokeAsync(["--db", database.Path, "--apply", "--report", reportPath]);
            Assert.Equal(0, applied.ExitCode);
            Assert.Contains("Re-queued decks: 1", applied.Output);
            var report = JsonSerializer.Deserialize<CardIdentityCollisionApplyReport>(await File.ReadAllTextAsync(reportPath))!;
            Assert.Equal(new[] { eligible }, report.DeckQueueIds);
            Assert.Equal(DateTimeKind.Utc, report.AppliedUtc.Kind);
            var after = await SnapshotQueueAsync(database.Connection, eligible);
            Assert.Equal(
                new[] { "content_hash", "processed", "refresh_requested_utc", "skip_reason", "transient_failure_count" },
                before.Zip(after).Where(pair => !pair.First.Equals(pair.Second)).Select(pair => pair.First.Key).ToArray());
            Assert.Equal(0L, after.Single(field => field.Key == "processed").Value);
            Assert.Equal(0L, after.Single(field => field.Key == "skipped").Value);
            Assert.Equal(0L, after.Single(field => field.Key == "transient_failure_count").Value);
            Assert.Null(after.Single(field => field.Key == "skip_reason").Value);
            Assert.Null(after.Single(field => field.Key == "content_hash").Value);
            var refreshRequested = await database.Connection.QuerySingleAsync<DateTime>(
                "SELECT refresh_requested_utc FROM deck_queue WHERE id = @eligible;", new { eligible });
            Assert.Equal(report.AppliedUtc, refreshRequested);
            Assert.Equal(summaryBefore - 1, await CommanderCountAsync(database.Connection));

            var again = await InvokeAsync(["--db", database.Path]);
            Assert.Equal(0, again.ExitCode);
            Assert.Contains("goblin / maybeboard: eligible=0, pending=2, skipped=2 (fetch_failure=1, not_found=1)", again.Output);

            var outcome = await InvokeAsync(["--db", database.Path, "--check-outcome", reportPath]);
            Assert.Equal(0, outcome.ExitCode);
            Assert.Contains($"deck_queue id={eligible}: pending", outcome.Output);
            Assert.Contains("pending: 1", outcome.Output);
            Assert.Equal(after, await SnapshotQueueAsync(database.Connection, eligible));
        });

    /// <summary>A report staging failure rolls back the queue and summary updates.</summary>
    [Fact]
    public Task InvokeAsync_UnwritableReport_RollsBackApply() =>
        WithDatabaseAsync(async database =>
        {
            var id = await database.SeedAsync("eligible", Entry("Goblin"));
            var before = await SnapshotQueueAsync(database.Connection, id);
            var reportPath = Path.Combine(database.Directory, "missing", "apply.json");

            var result = await InvokeAsync(["--db", database.Path, "--apply", "--report", reportPath]);

            Assert.NotEqual(0, result.ExitCode);
            Assert.Equal(before, await SnapshotQueueAsync(database.Connection, id));
            Assert.Equal(1, await CommanderCountAsync(database.Connection));
            Assert.False(File.Exists(reportPath));
        });

    [Theory]
    [InlineData("")]
    [InlineData("-journal")]
    public Task InvokeAsync_ReportTargetsDatabaseOrSidecar_RejectsWithoutWrites(string suffix) =>
        WithDatabaseAsync(async database =>
        {
            var id = await database.SeedAsync("eligible", Entry("Goblin"));
            var before = await SnapshotQueueAsync(database.Connection, id);
            var reportPath = database.Path + suffix;
            var filesBefore = Directory.GetFiles(database.Directory).OrderBy(path => path, StringComparer.Ordinal).ToArray();

            var result = await InvokeAsync(["--db", database.Path, "--apply", "--report", reportPath]);

            Assert.Equal(1, result.ExitCode);
            Assert.Contains("--report must use a different path from --db or its SQLite sidecar files.", result.Error);
            Assert.Equal(before, await SnapshotQueueAsync(database.Connection, id));
            Assert.Equal(filesBefore, Directory.GetFiles(database.Directory).OrderBy(path => path, StringComparer.Ordinal).ToArray());
        });

    [Fact]
    public Task InvokeAsync_ReportDestinationExists_RejectsWithoutRequeueing() =>
        WithDatabaseAsync(async database =>
        {
            var id = await database.SeedAsync("eligible", Entry("Goblin"));
            var before = await SnapshotQueueAsync(database.Connection, id);
            var reportPath = Path.Combine(database.Directory, "apply.json");
            const string originalReport = "existing report";
            await File.WriteAllTextAsync(reportPath, originalReport);

            var result = await InvokeAsync(["--db", database.Path, "--apply", "--report", reportPath]);

            Assert.Equal(1, result.ExitCode);
            Assert.Contains("--report destination already exists", result.Error);
            Assert.Equal(before, await SnapshotQueueAsync(database.Connection, id));
            Assert.Equal(originalReport, await File.ReadAllTextAsync(reportPath));
        });

    [Theory]
    [InlineData("{", "Could not read --check-outcome as apply report JSON.")]
    [InlineData("""{"AppliedUtc":"2026-01-01T00:00:00Z","DeckQueueIds":[1,1]}""", "distinct positive deck_queue ids")]
    public Task InvokeAsync_MalformedOutcomeReport_RejectsInput(string json, string expectedError) =>
        WithDatabaseAsync(async database =>
        {
            var reportPath = Path.Combine(database.Directory, "apply.json");
            await File.WriteAllTextAsync(reportPath, json);

            var result = await InvokeAsync(["--db", database.Path, "--check-outcome", reportPath]);

            Assert.Equal(1, result.ExitCode);
            Assert.Contains(expectedError, result.Error);
        });

    /// <summary>A second apply is empty until a still-matching deck is completed without a rewrite.</summary>
    [Fact]
    public Task ApplyAsync_RepeatedBeforeAndAfterUrlCompletion_RequeuesOnlyAfterCompletion() =>
        WithDatabaseAsync(async database =>
        {
            var id = await database.SeedAsync("retryable", Entry("Bat"));
            Assert.Equal(new[] { id }, (await database.ApplyAsync()).DeckQueueIds);
            Assert.Empty((await database.ApplyAsync()).DeckQueueIds);

            await database.Repository.MarkUrlDeckProcessedAsync("retryable", LegalCommanderDeck.CommanderName);

            Assert.Equal(new[] { id }, (await database.ApplyAsync()).DeckQueueIds);
        });

    /// <summary>The update rechecks the queue state captured during selection.</summary>
    [Fact]
    public Task RequeueAsync_SelectedDeckBecamePending_PreservesHashAndMarkers() =>
        WithDatabaseAsync(VerifyPendingRecheckAsync);

    /// <summary>The harvest removes a token observation while keeping the real observation, totals and aggregates.</summary>
    [Fact]
    public Task RunAsync_RealCardAndToken_RewritesOnlyTokenContribution() =>
        WithDatabaseAsync(database => VerifyHarvestAsync(database, keepRealCard: true));

    /// <summary>A token-only key loses its observations and totals after the normal harvest rewrite.</summary>
    [Fact]
    public Task RunAsync_TokenOnlyKey_RemovesFactsAndPreservesLiveRowMarker() =>
        WithDatabaseAsync(database => VerifyHarvestAsync(database, keepRealCard: false));

    /// <summary>Outcome labels match the labels operators see in the runbook.</summary>
    [Fact]
    public void OutcomeClasses_Labels_MatchRunbookText()
    {
        Assert.Equal("pending", CardIdentityCollisionOutcomeClasses.Pending);
        Assert.Equal("archived on 404", CardIdentityCollisionOutcomeClasses.ArchivedOn404);
        Assert.Equal("failed", CardIdentityCollisionOutcomeClasses.Failed);
        Assert.Equal("emptied for legality", CardIdentityCollisionOutcomeClasses.EmptiedForLegality);
        Assert.Equal("repaired", CardIdentityCollisionOutcomeClasses.Repaired);
        Assert.Equal("clear, rewrite unconfirmed", CardIdentityCollisionOutcomeClasses.ClearRewriteUnconfirmed);
        Assert.Equal("not repaired", CardIdentityCollisionOutcomeClasses.NotRepaired);
    }

    /// <summary>Outcome rules use the queue first and require proof of a successful rewrite.</summary>
    [Fact]
    public Task CheckOutcomeAsync_AllQueueAndRewriteStates_ClassifiesInRuleOrder() =>
        WithDatabaseAsync(VerifyOutcomesAsync);

    /// <summary>Checks the same cohort, update, harvest and outcome behavior on PostgreSQL.</summary>
    [CreatorSuppressionPostgresFact]
    public async Task ApplyAsync_Postgres_RepairsAndClassifiesLikeSqlite()
    {
        await WithDatabaseAsync(VerifyCohortAsync, postgres: true);
        await WithDatabaseAsync(VerifyNamesAsync, postgres: true);
        await WithDatabaseAsync(VerifyOutcomesAsync, postgres: true);
        await WithDatabaseAsync(database => VerifyHarvestAsync(database, keepRealCard: true), postgres: true);
        await WithDatabaseAsync(database => VerifyHarvestAsync(database, keepRealCard: false), postgres: true);
    }

    /// <summary>The shared connection-string environment variable requires the Postgres provider.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("Sqlite")]
    [InlineData("unknown")]
    public async Task InvokeAsync_EnvironmentConnectionWithoutPostgresProvider_RejectsTarget(string? provider)
    {
        var result = await InvokeAsync([], "Host=example.invalid;Database=repair;Password=secret", provider);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("DECKFLOW_DATABASE_PROVIDER=Postgres", result.Error);
        Assert.DoesNotContain("secret", result.Output + result.Error);
    }

    /// <summary>Checks the shared target flags and repair mode exclusivity without opening a connection.</summary>
    [Fact]
    public async Task InvokeAsync_ConflictingFlags_RejectsArguments()
    {
        Assert.Contains("--db cannot be combined", (await InvokeAsync(
            ["--db", "repair.db", "--connection-string", "Host=example.invalid"])).Error);
        Assert.Contains("--connection-string cannot be combined", (await InvokeAsync(
            ["--connection-string", "Host=example.invalid"], "Host=other.invalid")).Error);
        Assert.Contains("mutually exclusive", (await InvokeAsync(["--dry-run", "--apply"])).Error);
        Assert.Contains("mutually exclusive", (await InvokeAsync(["--apply", "--check-outcome", "apply.json"])).Error);
        Assert.Contains("require --apply", (await InvokeAsync(["--report", "apply.json"])).Error);
    }

    /// <summary>Preview permits existing sessions, while apply requires the same explicit override as purge.</summary>
    [CreatorSuppressionPostgresFact]
    public Task InvokeAsync_PostgresClientSession_RequiresOverrideOnApply() =>
        WithDatabaseAsync(async database =>
        {
            var id = await database.SeedAsync("blocked", Entry("Rhino"));
            var connectionString = database.Info.ConnectionString;
            var builder = new NpgsqlConnectionStringBuilder(connectionString);
            var pid = await database.Connection.ExecuteScalarAsync<int>("SELECT pg_backend_pid();");
            var preview = await InvokeAsync([], connectionString);
            Assert.Equal(0, preview.ExitCode);
            Assert.Contains($"Target: Postgres, host={builder.Host}, database={builder.Database ?? builder.Username}.", preview.Output);
            Assert.DoesNotContain(connectionString, preview.Output + preview.Error);

            var reportPath = Path.Combine(database.Directory, "apply.json");
            string[] args = ["--apply", "--report", reportPath];
            var refused = await InvokeAsync(args, connectionString);
            Assert.NotEqual(0, refused.ExitCode);
            Assert.Matches($"pid={pid} [^\r\n]*backend_type=client backend", refused.Output);
            Assert.Contains("--allow-other-connections", refused.Error);
            Assert.False(File.Exists(reportPath));
            Assert.Equal(1, await CommanderCountAsync(database.Connection));

            var applied = await InvokeAsync([.. args, "--allow-other-connections"], connectionString);
            Assert.Equal(0, applied.ExitCode);
            var report = JsonSerializer.Deserialize<CardIdentityCollisionApplyReport>(await File.ReadAllTextAsync(reportPath))!;
            Assert.Equal(new[] { id }, report.DeckQueueIds);
        }, postgres: true);

    private static async Task VerifyCohortAsync(TestDatabase database)
    {
        var eligible = await database.SeedAsync("cohort-match", Entry("Goblin"));
        await database.SeedAsync("cohort-real", Entry("_____ Goblin"), Entry("________ Goblin", "mainboard"));
        await database.SeedAsync("cohort-other-key", Entry("Shapeshifter"));
        await database.SeedAsync("cohort-pending", Entry("Bat"), processed: false);
        foreach (var reason in new[]
        {
            DeckSkipReasons.NotFound, DeckSkipReasons.FetchFailure, DeckSkipReasons.NotCommanderFormat,
            DeckSkipReasons.NoCommander, DeckSkipReasons.WrongSize, DeckSkipReasons.Retention
        })
        {
            await database.SeedAsync($"cohort-skipped-{reason}", Entry("Rhino"), skipReason: reason);
        }

        var retained = await database.SeedAsync("cohort-retained", Entry("Goblin"));
        await database.Connection.ExecuteAsync("UPDATE deck_queue SET retention_core_hash = 'kept' WHERE id = @retained;", new { retained });
        var url = await database.SeedAsync("1234", Entry("Illusion"), sourcePrefix: "archidekt_url:https://archidekt.com/decks/");
        // Enforce the prefix condition even for a non-live source with an explicit queue link.
        await database.Connection.ExecuteAsync(
            "UPDATE sources SET deck_queue_id = @url WHERE source = 'archidekt_url:https://archidekt.com/decks/1234';", new { url });

        Assert.Equal(new[] { eligible }, (await database.ApplyAsync()).DeckQueueIds);
    }

    private static async Task VerifyNamesAsync(TestDatabase database)
    {
        var illusion = await database.SeedAsync("name-illusion-token", Entry("Illusion"));
        await database.SeedAsync("name-illusion-real", Entry("iLLUSION // rEALITY"));
        await database.SeedAsync("name-bat-real", Entry("bAT-"));
        await database.SeedAsync("name-rhino-real", Entry("rHINO-"));
        await database.SeedAsync("name-goblin-real", Entry("_____ gOBLIN"), Entry("________ gOBLIN", "mainboard"));
        var nearMatch = await database.SeedAsync("name-near-match", Entry("Rhino--"));

        Assert.Equal(new[] { illusion, nearMatch }, (await database.ApplyAsync()).DeckQueueIds);
    }

    private static async Task VerifyPendingRecheckAsync(TestDatabase database)
    {
        var id = await database.SeedAsync("already-fetching", Entry("Bat"));
        var selected = await database.Repair.SelectCohortAsync(database.Connection, transaction: null, default);
        Assert.Equal(id, Assert.Single(selected).DeckQueueId);
        await database.Connection.ExecuteAsync(
            """
            UPDATE deck_queue SET processed = 0, content_hash = 'untouched', transient_failure_count = 2,
                refresh_requested_utc = '2025-01-01T00:00:00Z' WHERE id = @id;
            """, new { id });
        var before = await SnapshotQueueAsync(database.Connection, id);

        await using var transaction = await database.Connection.BeginTransactionAsync();
        var updated = await database.Repair.RequeueAsync(database.Connection, transaction, selected, DateTime.UtcNow, default);
        await transaction.CommitAsync();

        Assert.Empty(updated);
        Assert.Equal(before, await SnapshotQueueAsync(database.Connection, id));
    }

    private static async Task VerifyHarvestAsync(TestDatabase database, bool keepRealCard)
    {
        var deckId = keepRealCard ? "real-and-token" : "token-only";
        var real = Entry("_____ Goblin", "mainboard");
        var token = Entry(keepRealCard ? "Goblin" : "Rhino") with { IsNonDeckCard = true };
        var entries = LegalCommanderDeck.Complete(keepRealCard ? [real, token] : [token]);
        if (keepRealCard)
        {
            for (var index = 0; index < CategoryCacheSchema.DefaultMinObservationRows - 1; index++)
            {
                await database.SeedAsync($"qualifying-{index}", real);
            }
        }

        var id = await database.SeedAsync(deckId, entries);
        var key = token.NormalizedName;
        var before = await AggregateCountsAsync(database.Connection, key);
        Assert.Equal(keepRealCard ? (6L, 6L) : (1L, 0L), before);
        // An equal stored hash would take the unchanged path if apply failed to clear it.
        await database.Connection.ExecuteAsync("UPDATE deck_queue SET content_hash = @hash WHERE id = @id;",
            new { hash = DeckCategoryCacheWriter.ComputeCanonicalHash(entries), id });
        var report = await database.ApplyAsync();
        Assert.Contains(id, report.DeckQueueIds);

        var session = new ArchidektDeckCacheSession(database.Repository, new FakeImporter(deckId, entries),
            new RetentionReentryTests.EmptyRecentDecksImporter(), idlePollDelay: TimeSpan.FromMilliseconds(10));
        var result = await session.RunAsync(TimeSpan.FromMilliseconds(100));

        Assert.Equal(1, result.DecksUpdated);
        var names = await database.Connection.QueryAsync<string>(
            """
            SELECT o.card_name FROM card_category_observations o
            JOIN sources s ON s.id = o.source_id JOIN cards c ON c.id = o.card_id
            WHERE s.deck_queue_id = @id AND c.normalized_card_name = @key;
            """, new { id, key });
        Assert.Equal(keepRealCard ? new[] { real.Name } : Array.Empty<string>(), names);
        var boards = await database.Connection.QueryAsync<string>(
            """
            SELECT t.board FROM card_deck_totals t
            JOIN sources s ON s.id = t.source_id JOIN cards c ON c.id = t.card_id
            WHERE s.deck_queue_id = @id AND c.normalized_card_name = @key;
            """, new { id, key });
        Assert.Equal(keepRealCard ? new[] { "mainboard" } : Array.Empty<string>(), boards);
        Assert.Equal(keepRealCard ? (5L, 5L) : (0L, 0L), await AggregateCountsAsync(database.Connection, key));
        Assert.Equal(1, await database.Connection.QuerySingleAsync<long>(
            "SELECT has_stored_live_rows FROM deck_queue WHERE id = @id;", new { id }));
        var outcomes = await database.Repair.CheckOutcomeAsync(database.Connection, report);
        Assert.Equal(CardIdentityCollisionOutcomeClasses.Repaired, Assert.Single(outcomes, outcome => outcome.DeckQueueId == id).Classification);
    }

    private static async Task VerifyOutcomesAsync(TestDatabase database)
    {
        var cases = new (string Name, string Class, string? SkipReason)[]
        {
            ("pending", CardIdentityCollisionOutcomeClasses.Pending, null),
            ("pending-replaced", CardIdentityCollisionOutcomeClasses.Pending, null),
            ("archived", CardIdentityCollisionOutcomeClasses.ArchivedOn404, DeckSkipReasons.NotFound),
            ("not-found-live", CardIdentityCollisionOutcomeClasses.Failed, DeckSkipReasons.NotFound),
            ("wrong-size", CardIdentityCollisionOutcomeClasses.EmptiedForLegality, DeckSkipReasons.WrongSize),
            ("wrong-format", CardIdentityCollisionOutcomeClasses.EmptiedForLegality, DeckSkipReasons.NotCommanderFormat),
            ("no-commander", CardIdentityCollisionOutcomeClasses.EmptiedForLegality, DeckSkipReasons.NoCommander),
            ("fetch-failure", CardIdentityCollisionOutcomeClasses.Failed, DeckSkipReasons.FetchFailure),
            ("rewritten", CardIdentityCollisionOutcomeClasses.Repaired, null),
            ("still-matching", CardIdentityCollisionOutcomeClasses.NotRepaired, null),
            ("newer-live-still-matching", CardIdentityCollisionOutcomeClasses.NotRepaired, null),
            ("empty-then-url", CardIdentityCollisionOutcomeClasses.ClearRewriteUnconfirmed, null),
            ("newer-non-live-source", CardIdentityCollisionOutcomeClasses.ClearRewriteUnconfirmed, null)
        };
        var caseIds = new List<long>();
        foreach (var test in cases)
        {
            caseIds.Add(await database.SeedAsync($"outcome-{test.Name}", Entry("Illusion")));
        }

        var apply = await database.ApplyAsync();
        Assert.All(caseIds, id => Assert.Contains(id, apply.DeckQueueIds));
        for (var index = 0; index < cases.Length; index++)
        {
            var test = cases[index];
            var deckId = $"outcome-{test.Name}";
            var source = $"archidekt_live:{deckId}";
            var id = caseIds[index];
            if (test.Name is "rewritten" or "pending-replaced")
            {
                await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(database.Repository, source, [Entry("Illusion // Reality")]);
            }
            else if (test.Name is "archived" or "wrong-size" or "wrong-format" or "no-commander" or "empty-then-url")
            {
                await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(database.Repository, source, []);
            }
            else if (test.Name == "newer-non-live-source")
            {
                await database.Connection.ExecuteAsync(
                    "DELETE FROM card_category_observations WHERE source_id IN (SELECT id FROM sources WHERE source = @source);",
                    new { source });
                await database.Connection.ExecuteAsync(
                    "INSERT INTO sources (source, deck_queue_id, harvested_utc) VALUES (@urlSource, @id, @harvestedUtc);",
                    new { urlSource = ArchidektApiUrl.BuildUrlSource(deckId), id, harvestedUtc = apply.AppliedUtc.AddSeconds(1) });
            }
            if (test.Name is "still-matching" or "newer-live-still-matching" or "empty-then-url" or "newer-non-live-source")
            {
                var harvestedUtc = apply.AppliedUtc.AddSeconds(test.Name == "newer-live-still-matching" ? 1 : -1);
                await database.Connection.ExecuteAsync(
                    "UPDATE sources SET harvested_utc = @harvestedUtc WHERE source = @source;",
                    new { source, harvestedUtc });
            }
            if (test.Name == "archived")
            {
                await database.Connection.ExecuteAsync(
                    "INSERT INTO deck_category_archive_manifest (deck_queue_id, archived_utc, format_version, payload) VALUES (@id, @archived, 1, @payload);",
                    new { id, archived = DateTime.UtcNow.ToString("O"), payload = new byte[] { 1 } });
            }
            if (test.SkipReason is not null)
            {
                await database.Repository.MarkDeckProcessedAsync(deckId, LegalCommanderDeck.CommanderName, skip: true, skipReason: test.SkipReason);
            }
            else if (test.Name is "rewritten" or "empty-then-url" or "still-matching" or "newer-live-still-matching" or "newer-non-live-source")
            {
                await database.Repository.MarkUrlDeckProcessedAsync(deckId, LegalCommanderDeck.CommanderName);
            }
        }

        const long missingQueueId = long.MaxValue;
        var outcomes = await database.Repair.CheckOutcomeAsync(database.Connection,
            apply with { DeckQueueIds = [.. caseIds, missingQueueId] });
        Assert.Equal(cases.Select(test => test.Class).Append(CardIdentityCollisionOutcomeClasses.NotRepaired),
            outcomes.Select(outcome => outcome.Classification));

        // Completed failures must stay out of subsequent applies even when their matching rows remain.
        var remaining = await database.ApplyAsync();
        Assert.Equal(caseIds.Where((_, index) => cases[index].Name is "still-matching" or "newer-live-still-matching"),
            remaining.DeckQueueIds);
    }

    private static DeckEntry Entry(string name, string board = "maybeboard", string category = "Ramp") =>
        new() { Name = name, NormalizedName = CardNormalizer.Normalize(name), Board = board, Category = category, Quantity = 1 };

    private static Task<long> CommanderCountAsync(DbConnection connection) =>
        connection.QuerySingleOrDefaultAsync<long>("SELECT deck_count FROM processed_commander_summary WHERE commander_name = @name;",
            new { name = LegalCommanderDeck.CommanderName });

    private static async Task<KeyValuePair<string, object?>[]> SnapshotQueueAsync(DbConnection connection, long id)
    {
        var row = await connection.QuerySingleAsync("SELECT * FROM deck_queue WHERE id = @id;", new { id });
        return ((IDictionary<string, object?>)row).OrderBy(field => field.Key, StringComparer.Ordinal).ToArray();
    }

    private static Task<(long Summary, long Qualified)> AggregateCountsAsync(DbConnection connection, string key) =>
        connection.QuerySingleAsync<(long, long)>(
            """
            SELECT COALESCE((SELECT SUM(s.observation_rows) FROM card_category_summary s JOIN cards c ON c.id = s.card_id WHERE c.normalized_card_name = @key), 0),
                   COALESCE((SELECT SUM(q.observation_rows) FROM card_category_qualified q JOIN cards c ON c.id = q.card_id WHERE c.normalized_card_name = @key), 0);
            """, new { key });

    private static async Task<(int ExitCode, string Output, string Error)> InvokeAsync(
        string[] args, string? connectionString = null, string? provider = "Postgres")
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var root = new RootCommand();
        root.AddCommand(CardIdentityCollisionRepairCommand.Create(name => name switch
        {
            "DECKFLOW_DATABASE_CONNECTION_STRING" => connectionString,
            "DECKFLOW_DATABASE_PROVIDER" => provider,
            _ => null
        }, output, error));
        var code = await AgentToolCommandLine.InvokeAsync(root, ["repair-card-identity-collisions", .. args]);
        return (code, output.ToString(), error.ToString());
    }

    private static async Task WithDatabaseAsync(Func<TestDatabase, Task> verify, bool postgres = false)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "repair.db");
            if (!postgres)
            {
                var sqlite = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false };
                await VerifyDatabaseAsync(new RelationalDatabaseConnection(RelationalDatabaseProvider.Sqlite, sqlite.ConnectionString));
                return;
            }

            var testConnection = Environment.GetEnvironmentVariable("DECKFLOW_TEST_POSTGRES")!;
            var schema = $"identity_repair_{Guid.NewGuid():N}";
            await using var admin = new NpgsqlConnection(testConnection);
            await admin.OpenAsync();
            await admin.ExecuteAsync($"CREATE SCHEMA {schema};");
            try
            {
                var builder = new NpgsqlConnectionStringBuilder(testConnection) { SearchPath = schema, Pooling = false };
                await VerifyDatabaseAsync(new RelationalDatabaseConnection(RelationalDatabaseProvider.Postgres, builder.ConnectionString));
            }
            finally
            {
                await admin.ExecuteAsync($"DROP SCHEMA {schema} CASCADE;");
            }

            async Task VerifyDatabaseAsync(RelationalDatabaseConnection info)
            {
                var repository = new CategoryKnowledgeRepository(info);
                await repository.EnsureSchemaAsync();
                await using var connection = await info.OpenConnectionAsync();
                await verify(new TestDatabase(info, connection, repository, directory.FullName, path));
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private sealed record TestDatabase(
        RelationalDatabaseConnection Info, DbConnection Connection, CategoryKnowledgeRepository Repository, string Directory, string Path)
    {
        public CardIdentityCollisionRepair Repair { get; } = new(Info.IsPostgres);

        public Task<CardIdentityCollisionApplyReport> ApplyAsync() =>
            Repair.ApplyAsync(Connection, static (_, _) => Task.CompletedTask);

        public Task<long> SeedAsync(
            string deckId, DeckEntry entry, DeckEntry? secondEntry = null, bool processed = true,
            string? skipReason = null, string sourcePrefix = "archidekt_live:") =>
            SeedAsync(deckId, secondEntry is null ? [entry] : [entry, secondEntry], processed, skipReason, sourcePrefix);

        public async Task<long> SeedAsync(
            string deckId, IReadOnlyList<DeckEntry> entries, bool processed = true,
            string? skipReason = null, string sourcePrefix = "archidekt_live:")
        {
            await Repository.AddDeckIdsAsync([deckId]);
            var batch = DeckCategoryCacheWriter.BuildCanonicalBatch(entries, includeNonDeckCards: true);
            await Repository.PersistDeckCategoryBatchAsync(sourcePrefix + deckId, batch.Observations, batch.Totals);
            if (processed)
            {
                await Repository.MarkDeckProcessedAsync(deckId, LegalCommanderDeck.CommanderName,
                    skip: skipReason is not null, metadata: LegalCommanderDeck.Metadata(), skipReason: skipReason);
            }

            return await Connection.QuerySingleAsync<long>("SELECT id FROM deck_queue WHERE deck_id = @deckId;", new { deckId });
        }
    }

    private sealed class FakeImporter(string deckId, IReadOnlyList<DeckEntry> entries) : IArchidektDeckImporter
    {
        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
        {
            Assert.Equal(deckId, urlOrDeckId);
            return Task.FromResult(entries.ToList());
        }

        public Task<ArchidektDeckImportResult> ImportWithMetadataAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
        {
            Assert.Equal(deckId, urlOrDeckId);
            return Task.FromResult(LegalCommanderDeck.Result(entries));
        }
    }
}
