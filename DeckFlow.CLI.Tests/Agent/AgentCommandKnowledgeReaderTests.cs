using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Reporting;
using DeckFlow.Core.Storage;
using DeckFlow.Core.Tests.Agent.Fixtures;
using DeckFlow.Web.Services.CutLab;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Exercises category reads from the SQLite snapshot used by sealed agent runs.</summary>
public sealed class AgentCommandKnowledgeReaderTests
{
    private const string CardName = "Test Spell";
    private const string CommanderName = "Test Commander";
    private const string Category = "Recursion";
    private const int DeckCount = 5;

    [Fact]
    public async Task Read_SealedLocalHost_ReturnsStoredKnowledgeWithoutChangingSnapshot()
    {
        using var database = new KnowledgeDatabase();
        await database.SeedAsync(CardName, CommanderName);
        var snapshot = database.Snapshot();
        await using var host = BuildHost(database);
        var reader = host.GetRequiredService<ICategoryKnowledgeReader>();

        AssertStoredRow(Assert.Single(await reader.GetCategoryRowsAsync(CardName)));
        AssertStoredRow(Assert.Single(await reader.GetCategoryRowsForCommanderAsync(CommanderName)));
        AssertStoredRow(Assert.Single(await reader.GetCategoryRowsForCommanderAsync(CommanderName, maxRows: 1)));
        var categoryKey = CategoryCanonicalizer.CanonicalKey(Category);
        Assert.Equal(DeckCount, (await reader.GetCategoryDeckCountsForCommanderAsync(CommanderName))[categoryKey]);
        var commander = await reader.GetCommanderCategoryKnowledgeAsync(CommanderName);
        AssertStoredRow(Assert.Single(commander.Rows));
        Assert.Equal(DeckCount, commander.DeckCountsByCanonicalKey[categoryKey]);
        Assert.Equal(DeckCount, await reader.GetProcessedDeckCountAsync());
        Assert.Equal(DeckCount, await reader.GetCommanderDeckCountAsync(CommanderName));
        Assert.Equal(Category, Assert.Single(await reader.GetCategoriesAsync(CardName)));
        Assert.Equal(DeckCount, (await reader.GetCategoryDeckCountsAsync(CardName))[categoryKey]);
        Assert.Equal(Category, Assert.Single((await reader.GetCategoriesForNamesAsync([CardName]))[CardName]));
        Assert.Equal(Category, Assert.Single((await reader.GetCategoriesForNamesAsync(
            [CardName], CategoryLookupOptions.CutLabMeaningful))[CardName]));
        var boardRole = Assert.Single((await reader.GetBoardRolesForNamesAsync([CardName], "mainboard"))[CardName]);
        Assert.Equal(categoryKey, boardRole.CanonicalRole);
        Assert.Equal((long)DeckCount, boardRole.DecksWithRole);
        Assert.Equal(DeckCount, (await reader.GetCardDeckTotalsAsync(CardName)).TotalDeckCount);

        database.AssertUnchanged(snapshot);

        static void AssertStoredRow(CategoryKnowledgeRow row)
        {
            Assert.Equal(CardName, row.CardName);
            Assert.Equal(Category, row.Category);
            Assert.Equal(DeckCount, row.Count);
        }
    }

    [Fact]
    public async Task ObserveDeckToolAsync_CategorySuggestWithSealedLocalKnowledge_ReturnsStoredCategory()
    {
        using var database = new KnowledgeDatabase();
        using var run = new AgentWorkflowFixture(Request(AgentMode.Tune, Deck(100)));
        var commander = run.Catalog.Names[AgentWorkflowFixture.Commander];
        await database.SeedAsync(commander, commander);
        var snapshot = database.Snapshot();
        using var transport = new RejectHttpRequests();
        var session = new AgentObservationSession(run.Store, run.RunId, database.Folder, null, run.Clock,
            _ => null, transportHandlerFactory: () => transport, sealedFeatureFlags: run.Spec.ToolSettings.FeatureFlags);

        var observation = Assert.IsType<AgentEvidence<ObservedCategorySuggest>>(await session.ObserveDeckToolAsync(
            AgentKnowledgeSource.Local, "category-suggest", run.Spec.ToolSettings, run.Initial, null, run.Catalog,
            commander, null, CancellationToken.None));
        var result = Assert.IsType<ObservedCategorySuggest>(observation.Result);
        Assert.False(result.NothingFound);
        Assert.Equal(Category, Assert.Single(result.InferredCategories).Text);
        Assert.Equal(DeckCount, result.TotalDeckCount);

        Assert.Equal(0, transport.RequestCount);
        database.AssertUnchanged(snapshot);
    }

    [Fact]
    public async Task MeasureAsync_RoleCountWithSealedLocalKnowledge_ReturnsMeasuredCount()
    {
        using var database = new KnowledgeDatabase();
        var spell = Id(4);
        var request = Request(AgentMode.Tune, Deck(100, Card(spell))) with
        {
            Goals = [new AgentGoal { Kind = AgentGoalKind.RoleCount, Unit = AgentGoalUnit.Count, Subject = CutLabRoleKeys.Recursion }]
        };
        using var run = new AgentWorkflowFixture(request);
        using var scryfall = new AgentRoleCountProducerFixture { SpellOracleText = string.Empty };
        await database.SeedAsync(run.Catalog.Names[spell], run.Catalog.Names[AgentWorkflowFixture.Commander]);
        var snapshot = database.Snapshot();
        var producer = new AgentRoleCountGoalProducer(run.Store, database.Folder, run.Catalog.Names, run.Clock,
            () => scryfall.CreateTransport(run.Catalog.Names));
        var candidate = run.Initial with { RevisionId = Id(999) };

        var measurements = await producer.MeasureAsync(run.State, run.Initial, candidate, [0]);

        Assert.Null(measurements[run.Initial.RevisionId][0].OmissionReason);
        Assert.Equal(1m, measurements[run.Initial.RevisionId][0].Evidence?.Result?.Value);
        Assert.NotEmpty(scryfall.Requests);
        Assert.All(scryfall.Requests, uri => Assert.Equal("api.scryfall.com", uri.Host));

        database.AssertUnchanged(snapshot);
    }

    [Fact]
    public async Task BuildAsync_SealedLocalKnowledge_AssignsRoleWithoutHttp()
    {
        using var database = new KnowledgeDatabase();
        await database.SeedAsync(CardName, CommanderName);
        var snapshot = database.Snapshot();
        using var transport = new RejectHttpRequests();
        await using var host = BuildHost(database, transport);
        var builder = new CutLabAnalysisContextBuilder(host.GetRequiredService<IScryfallCardResolver>(),
            new CutLabResolvedCardCache(), host.GetRequiredService<ScryfallReferenceResolver>(),
            spellbook: null, categoryKnowledge: host.GetRequiredService<ICategoryKnowledgeReader>());

        var context = await builder.BuildAsync(
            [new CutLabPoolCard { Name = CardName, Quantity = 1 }], string.Empty, [],
            preResolvedCards: [new ScryfallCardData { Name = CardName, TypeLine = "Sorcery", OracleText = string.Empty }]);

        Assert.True(context.Classification.CategoryDataAvailable);
        Assert.Contains(CutLabRoleKeys.Recursion, context.RolesByCardName[CardName]);

        Assert.Equal(0, transport.RequestCount);
        database.AssertUnchanged(snapshot);
    }

    [Theory]
    [InlineData(false, "no such table")]
    [InlineData(true, "no such column")]
    public async Task GetCategoriesForNamesAsync_IncompleteLocalSchema_ThrowsQueryErrorWithoutChangingSnapshot(
        bool hasTables, string expectedError)
    {
        using var database = new KnowledgeDatabase();
        if (hasTables)
        {
            await database.SeedAsync(CardName, CommanderName);
            await database.ExecuteAsync("ALTER TABLE cards RENAME COLUMN normalized_card_name TO legacy_card_name");
        }
        else
        {
            await database.ExecuteAsync("PRAGMA user_version = 1");
        }

        var snapshot = database.Snapshot();
        await using var host = BuildHost(database);
        var reader = host.GetRequiredService<ICategoryKnowledgeReader>();

        var exception = await Assert.ThrowsAsync<SqliteException>(() => reader.GetCategoriesForNamesAsync([CardName]));

        Assert.Equal(1, exception.SqliteErrorCode);
        Assert.Contains(expectedError, exception.Message);
        database.AssertUnchanged(snapshot);
    }

    [Fact]
    public async Task EnsureSchemaAsync_NewWritableRepository_CreatesSchema()
    {
        using var database = new KnowledgeDatabase();
        Assert.False(File.Exists(database.Path));

        await database.Repository.EnsureSchemaAsync();

        await using var connection = new SqliteConnection(database.WritableConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM crawl_state WHERE key = 'stored_live_rows_backfill_complete'";
        Assert.Equal("1", await command.ExecuteScalarAsync());
    }

    private static ServiceProvider BuildHost(KnowledgeDatabase database, RejectHttpRequests? transport = null)
    {
        var budget = new AgentObservationRequestBudget(() => transport ?? new RejectHttpRequests());
        return AgentToolHost.Build(new AgentToolHostOptions(AgentKnowledgeSource.Local, database.Folder, AppContext.BaseDirectory, null),
            budget, sealedFlags: new Dictionary<string, bool>());
    }

    private sealed class KnowledgeDatabase : IDisposable
    {
        internal string Folder { get; } = Directory.CreateTempSubdirectory("deckflow-sealed-knowledge-").FullName;
        internal string Path => System.IO.Path.Combine(Folder, "category-knowledge.db");
        internal string WritableConnectionString => RelationalDatabaseConnection.FromSqlitePath(Path).ConnectionString;
        internal CategoryKnowledgeRepository Repository => new(Path);

        internal async Task SeedAsync(string card, string commander)
        {
            var repository = Repository;
            var deckIds = Enumerable.Range(1, DeckCount).Select(index => $"test-deck-{index}").ToArray();
            await repository.AddDeckIdsAsync(deckIds);
            foreach (var deckId in deckIds)
            {
                await repository.MarkDeckProcessedAsync(deckId, commander);
                var source = $"archidekt_live:{deckId}";
                await repository.PersistObservedCategoriesAsync(source, card, [Category], deckCountIncrement: 1);
                await repository.PersistCardDeckTotalsAsync(source, card);
            }
        }

        internal async Task ExecuteAsync(string sql)
        {
            await using var connection = new SqliteConnection(WritableConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }

        internal (byte[] Bytes, string[] Entries) Snapshot()
        {
            ClearConnectionPools();
            return (File.ReadAllBytes(Path), Entries());
        }

        internal void AssertUnchanged((byte[] Bytes, string[] Entries) snapshot)
        {
            ClearConnectionPools();
            Assert.Equal(snapshot.Bytes, File.ReadAllBytes(Path));
            Assert.Equal(snapshot.Entries, Entries());
        }

        private string[] Entries() => Directory.GetFileSystemEntries(Folder).Order(StringComparer.Ordinal).ToArray();

        public void Dispose()
        {
            ClearConnectionPools();
            Directory.Delete(Folder, recursive: true);
        }

        private void ClearConnectionPools()
        {
            // Pooled connections can keep the file open and delay a WAL checkpoint.
            // Compare database bytes and folder entries only after the connections close.
            using var writable = new SqliteConnection(WritableConnectionString);
            using var readOnly = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = Path,
                Mode = SqliteOpenMode.ReadOnly
            }.ToString());
            SqliteConnection.ClearPool(writable);
            SqliteConnection.ClearPool(readOnly);
        }
    }

    private sealed class RejectHttpRequests : HttpMessageHandler
    {
        private int _requestCount;

        internal int RequestCount => Volatile.Read(ref _requestCount);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requestCount);
            throw new InvalidOperationException("Local category reads must not make HTTP requests.");
        }
    }
}
