using System.Collections.Concurrent;
using System.CommandLine;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Agent;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Integration.CategoryKnowledgeApi;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.OracleTags;
using DeckFlow.Core.Storage;
using DeckFlow.Core.Tests.CategoryKnowledgeApi;
using DeckFlow.Web.Services.CutLab;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Polly;
using RestSharp;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCatalogRoleTests
{
    private static readonly Guid Ramp = Id(910);
    private static readonly Guid TwoRoles = Id(911);
    private static readonly Guid DoubleFaced = Id(912);
    private static readonly Guid Unclassified = Id(913);
    private static readonly Guid Unverified = Id(914);
    private static readonly Guid OracleId = Id(915);
    private static readonly Guid CommanderId = Fixtures.AgentWorkflowFixture.Commander;

    [Fact]
    public async Task InitAsync_LocalKnowledge_StoresRolesAndAvailability()
    {
        using var run = new Run();
        await run.SeedCategoriesAsync();
        var catalog = await run.InitAsync();

        Assert.True(catalog.CardDetails!.CategoryDataAvailable);
        Assert.Contains(CutLabRoleKeys.Ramp, catalog.Cards[Ramp].Roles!);
        Assert.Contains(CutLabRoleKeys.Recursion, catalog.Cards[Ramp].Roles!);
        Assert.Equal(2, run.HttpRequests);
    }

    [Fact]
    public async Task InitAsync_NoKnowledgeOrCardNamePermission_StoresOrderedTextRolesWithoutMoreRequests()
    {
        using var run = new Run();
        var catalog = await run.InitAsync();

        Assert.False(catalog.CardDetails!.CategoryDataAvailable);
        Assert.False(File.Exists(run.KnowledgePath));
        Assert.Contains(CutLabRoleKeys.Ramp, catalog.Cards[Ramp].Roles!);
        Assert.Equal(new[] { "ramp", "draw", "engines" },
            catalog.Cards[TwoRoles].Roles!);
        Assert.Contains(CutLabRoleKeys.Lands, catalog.Cards[DoubleFaced].Roles!);
        Assert.Contains(CutLabRoleKeys.InteractionTargeted, catalog.Cards[DoubleFaced].Roles!);
        Assert.Equal(new[] { CutLabRoleKeys.Residual }, catalog.Cards[Unclassified].Roles!);
        Assert.Empty(catalog.Cards[Unverified].Roles!);
        Assert.Equal(2, run.HttpRequests);
    }

    [Fact]
    public async Task InitAsync_InvalidLocalKnowledge_StoresTextRolesAndUnavailableMarker()
    {
        using var run = new Run();
        await File.WriteAllTextAsync(run.KnowledgePath, "Invalid SQLite database");
        var catalog = await run.InitAsync();

        Assert.False(catalog.CardDetails!.CategoryDataAvailable);
        Assert.Contains(CutLabRoleKeys.Ramp, catalog.Cards[Ramp].Roles!);
        Assert.Equal("Invalid SQLite database", await File.ReadAllTextAsync(run.KnowledgePath));
        Assert.Equal(2, run.HttpRequests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InitAsync_OracleTagIndex_UsesSealedFlag(bool enabled)
    {
        using var run = new Run(enabled);
        var catalog = await run.InitAsync();

        Assert.Equal(enabled, catalog.Cards[Unclassified].Roles!.Contains(CutLabRoleKeys.Recursion));
        Assert.Equal(2, run.HttpRequests);
    }

    [Fact]
    public async Task InitAsync_RoleAssignmentThrows_StoresCatalogWithUnassignedRoles()
    {
        using var run = new Run(onRoleAssignment: () => throw new InvalidOperationException("Role index failed."));
        using var api = new RoleApi("remote");
        var catalog = await run.InitAsync(api: api);

        Assert.False(catalog.CardDetails!.CategoryDataAvailable);
        Assert.All(catalog.Cards.Values, card => Assert.Null(card.Roles));
        using var reply = JsonDocument.Parse(api.Stdout.ToString());
        var warning = Assert.Single(RoleWarnings(reply.RootElement));
        Assert.Contains("Initial catalog role assignment failed.", warning);
        Assert.Contains("DECKFLOW_AGENT_API_URL", warning);
        api.AssertNoLeaks(run);
    }

    [Fact]
    public async Task InitAsync_OwnerCancelsDuringRoleAssignment_LeavesNoRun()
    {
        using var cancellation = new CancellationTokenSource();
        using var run = new Run(onRoleAssignment: cancellation.Cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.InitAsync(cancellation.Token));

        Assert.Null(run.Request.RunId);
        Assert.False(Directory.Exists(System.IO.Path.Combine(run.Folder, "agent-runs")));
        Assert.Equal(2, run.HttpRequests);
    }

    [Theory]
    [InlineData("remote", true, 1)]
    [InlineData("local", true, 0)]
    [InlineData("old-local", true, 1)]
    [InlineData("old-local-no-key", false, 0)]
    [InlineData("old-local-remote-error", false, 1)]
    [InlineData("no-key", false, 0)]
    [InlineData("supervised", false, 0)]
    public async Task InitAsync_CategorySourcesVary_UsesFirstWorkingSource(string scenario, bool available, int requests)
    {
        using var run = new Run();
        using var api = new RoleApi(scenario);
        if (scenario == "local")
        {
            await run.SeedCategoriesAsync();
        }
        else if (scenario.StartsWith("old-local", StringComparison.Ordinal))
        {
            await using var connection = new SqliteConnection(RelationalDatabaseConnection.FromSqlitePath(run.KnowledgePath).ConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE legacy_category_data (name TEXT)";
            await command.ExecuteNonQueryAsync();
        }

        var catalog = await run.InitAsync(api: api);

        Assert.Equal(available, catalog.CardDetails!.CategoryDataAvailable);
        Assert.Equal(available, catalog.Cards[Ramp].Roles!.Contains(CutLabRoleKeys.Recursion));
        Assert.Contains(CutLabRoleKeys.Ramp, catalog.Cards[Ramp].Roles!);
        Assert.Equal(requests, api.Requests.Count);
        Assert.Equal(requests, api.HostsBuilt);
        api.AssertBatchRequests();
        api.AssertNoLeaks(run);
    }

    [Fact]
    public async Task InitAsync_CandidateBoardPresent_SendsOnlyInitialDeckAndCommanderNames()
    {
        using var run = new Run();
        using var api = new RoleApi("remote");

        var catalog = await run.InitAsync(api: api, candidateBoard: true);

        var request = Assert.Single(api.Requests);
        var body = JsonSerializer.Deserialize<CategoriesForNamesRequest>(request.Body!, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(RoleTransport.Names.Where(pair => pair.Key != TwoRoles).Select(pair => pair.Value).Order(),
            body.Names.Order());
        Assert.True(catalog.CardDetails!.CategoryDataAvailable);
        Assert.Contains(CutLabRoleKeys.Draw, catalog.Cards[TwoRoles].Roles!);
        Assert.DoesNotContain(CutLabRoleKeys.Recursion, catalog.Cards[TwoRoles].Roles!);
        Assert.Equal(2, run.HttpRequests);
        api.AssertBatchRequests();
        api.AssertNoLeaks(run);
    }

    [Theory]
    [InlineData("redirect", 1)]
    [InlineData("404", 1)]
    [InlineData("500", 1)]
    [InlineData("malformed", 1)]
    [InlineData("null-list", 1)]
    [InlineData("null-entry", 1)]
    [InlineData("connection", 1)]
    [InlineData("hanging", 1)]
    [InlineData("missing-key-file", 0)]
    [InlineData("empty-key-file", 0)]
    [InlineData("oversized-key-file", 0)]
    [InlineData("source-error", 0)]
    public async Task InitAsync_RemoteSourceFails_StoresTextRolesWithoutLeakingSecrets(string scenario, int requests)
    {
        using var run = new Run();
        using var api = new RoleApi(scenario);

        var catalog = await run.InitAsync(api: api);

        Assert.False(catalog.CardDetails!.CategoryDataAvailable);
        Assert.Contains(CutLabRoleKeys.Ramp, catalog.Cards[Ramp].Roles!);
        Assert.DoesNotContain(CutLabRoleKeys.Recursion, catalog.Cards[Ramp].Roles!);
        Assert.Equal(requests, api.Requests.Count);
        if (scenario == "redirect")
        {
            using var reply = JsonDocument.Parse(api.Stdout.ToString());
            var warning = Assert.Single(RoleWarnings(reply.RootElement));
            Assert.Contains("Initial catalog category lookup failed.", warning);
            Assert.Contains("DECKFLOW_AGENT_API_URL", warning);
        }

        if (scenario == "source-error")
        {
            Assert.Contains(api.Logs, line => line.Contains("Category data was unavailable for initial role assignment.",
                StringComparison.Ordinal));
        }
        api.AssertBatchRequests();
        api.AssertNoLeaks(run);
    }

    /// <summary>Verifies that an invalid URL warns only when an API key is configured.</summary>
    [Theory]
    [InlineData("http-key", true)]
    [InlineData("http-no-key", false)]
    public async Task InitAsync_DisallowedHttpUrl_UsesCardTextAndWarnsOnlyWithKey(string scenario, bool expectWarning)
    {
        using var run = new Run();
        using var api = new RoleApi(scenario);

        var catalog = await run.InitAsync(api: api);

        Assert.False(catalog.CardDetails!.CategoryDataAvailable);
        Assert.Contains(CutLabRoleKeys.Ramp, catalog.Cards[Ramp].Roles!);
        Assert.Equal(0, api.HostsBuilt);
        Assert.Empty(api.Requests);
        using var reply = JsonDocument.Parse(api.Stdout.ToString());
        if (expectWarning)
        {
            var warning = Assert.Single(RoleWarnings(reply.RootElement));
            Assert.Contains("API was not used because the URL configured by DECKFLOW_AGENT_API_URL is not allowed", warning);
            Assert.DoesNotContain("www.deckflow.gg", warning);
        }
        else
        {
            Assert.Empty(RoleWarnings(reply.RootElement));
        }

        api.AssertNoLeaks(run);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreviewAsync_NewCard_StoresRolesWithoutAnotherExternalLookup(bool localKnowledge)
    {
        using var run = new Run();
        using var api = new RoleApi("remote");
        await run.InitAsync(previewAddition: true);
        if (localKnowledge)
        {
            await run.SeedCategoriesAsync();
        }

        var requestsBefore = run.HttpRequests;
        var (state, _) = await run.PreviewAsync(api, Ramp, Island);
        var card = run.ReadExtension(state).Cards[Ramp];

        Assert.Contains(CutLabRoleKeys.Ramp, card.Roles!);
        Assert.Equal(localKnowledge, card.Roles!.Contains(CutLabRoleKeys.Recursion));
        Assert.Equal(requestsBefore + 1, run.HttpRequests);
        Assert.Empty(api.Requests);
        Assert.Equal(0, api.HostsBuilt);
        Assert.Equal(1, state.GetChargedCost().Proposals);
    }

    /// <summary>Compares the preview and proposal charge with and without a role assignment failure.</summary>
    [Fact]
    public async Task PreviewAsync_RoleAssignmentFails_PreservesEvaluationChangesAndProposalCharge()
    {
        var roleAttempts = 0;
        using var run = new Run(onRoleAssignment: () =>
        {
            if (++roleAttempts > 1)
            {
                throw new InvalidOperationException("Role index failed.");
            }
        });
        using var api = new RoleApi("remote");
        await run.InitAsync(previewAddition: true);

        var (state, failedRolesPreview) = await run.PreviewAsync(api, Ramp, Island);

        Assert.Equal(2, roleAttempts);
        Assert.Null(run.ReadExtension(state).Cards[Ramp].Roles);
        Assert.Equal(1, state.GetChargedCost().Proposals);
        Assert.Empty(api.Requests);

        using var successfulRun = new Run();
        await successfulRun.InitAsync(previewAddition: true);
        var (successfulState, successfulPreview) = await successfulRun.PreviewAsync(api, Ramp, Island);

        Assert.Contains(CutLabRoleKeys.Ramp, successfulRun.ReadExtension(successfulState).Cards[Ramp].Roles!);
        Assert.Equal(successfulState.GetChargedCost().Proposals, state.GetChargedCost().Proposals);
        Assert.Equal(successfulPreview.GetProperty("evaluation").GetRawText(),
            failedRolesPreview.GetProperty("evaluation").GetRawText());
        var failedRolesChanges = failedRolesPreview.GetProperty("changes");
        var successfulChanges = successfulPreview.GetProperty("changes");
        Assert.Equal(state.CurrentRevisionId, failedRolesChanges.GetProperty("baseRevisionId").GetGuid());
        Assert.Equal(successfulState.CurrentRevisionId, successfulChanges.GetProperty("baseRevisionId").GetGuid());
        Assert.Equal(successfulChanges.GetProperty("adds").GetRawText(), failedRolesChanges.GetProperty("adds").GetRawText());
        Assert.Equal(successfulChanges.GetProperty("removes").GetRawText(), failedRolesChanges.GetProperty("removes").GetRawText());
    }

    [Fact]
    public async Task PreviewAsync_KnownCard_DoesNotStartRoleAssignment()
    {
        var roleAttempts = 0;
        using var run = new Run(onRoleAssignment: () => roleAttempts++);
        using var api = new RoleApi("remote");
        await run.InitAsync(previewAddition: true);
        var requestsBefore = run.HttpRequests;

        var hostsBefore = run.CardHostsBuilt;
        var (state, _) = await run.PreviewAsync(api, Island, TwoRoles);

        Assert.Equal(hostsBefore, run.CardHostsBuilt);
        Assert.Equal(1, roleAttempts);
        Assert.Empty(state.CatalogExtensionHashes);
        Assert.Equal(requestsBefore, run.HttpRequests);
        Assert.Empty(api.Requests);
        Assert.Equal(0, api.HostsBuilt);
    }

    private sealed class Run(bool oracleTags = false, Action? onRoleAssignment = null, bool confirmMissing = false)
        : IDisposable, IAgentRunRootProbe
    {
        private readonly RoleTransport _transport = new(confirmMissing);
        internal string Folder { get; } = Directory.CreateTempSubdirectory("deckflow-catalog-roles-").FullName;
        internal string KnowledgePath => System.IO.Path.Combine(Folder, "category-knowledge.db");
        internal AgentCommands.Request Request { get; } = new();
        internal int HttpRequests => _transport.RequestCount;
        internal int CardHostsBuilt { get; private set; }

        internal async Task SeedCategoriesAsync()
        {
            var repository = new CategoryKnowledgeRepository(KnowledgePath);
            var deckIds = Enumerable.Range(1, 25).Select(index => $"test-deck-{index}").ToArray();
            await repository.AddDeckIdsAsync(deckIds);
            foreach (var id in deckIds)
            {
                await repository.MarkDeckProcessedAsync(id, "Fixture Commander");
                await repository.PersistObservedCategoriesAsync($"archidekt_live:{id}", "Fixture Ramp",
                    ["Recursion"], deckCountIncrement: 1);
                await repository.PersistCardDeckTotalsAsync($"archidekt_live:{id}", "Fixture Ramp");
            }
        }

        internal async Task<AgentRunCardCatalog> InitAsync(CancellationToken cancellationToken = default, RoleApi? api = null,
            bool candidateBoard = false, bool previewAddition = false,
            IReadOnlyDictionary<Guid, string>? canonicalNames = null, ScriptedScryfall? scryfall = null)
        {
            var deck = new[]
            {
                Card(CommanderId, zone: AgentZone.CommandZone), Card(Island, candidateBoard ? 95 : 94),
                Card(Ramp), Card(TwoRoles), Card(DoubleFaced), Card(Unclassified), Card(Unverified)
            };
            if (previewAddition)
            {
                deck = [Card(CommanderId, zone: AgentZone.CommandZone), Card(Island, 98), Card(TwoRoles)];
            }

            var spec = new AgentCommandRunSpec
            {
                SchemaVersion = 1,
                Mode = AgentMode.Tune,
                PoolMode = AgentPoolMode.ApprovedList,
                ApprovedPool = previewAddition ? [Card(Island, 99), Card(TwoRoles), Card(Ramp)] : deck.Where(card => card.Zone == AgentZone.MainDeck && (!candidateBoard || card.CardId != TwoRoles)).ToArray(),
                Commanders = [new AgentCommanderSlot { CardId = CommanderId, Slot = 1 }],
                InitialDeck = candidateBoard ? deck.Where(card => card.CardId != TwoRoles).ToArray() : deck,
                CandidateBoards = candidateBoard ? [new() { Kind = AgentCandidateBoardKind.Maybeboard, CardIds = [TwoRoles] }] : null,
                Goals = [new AgentGoal
                {
                    Kind = AgentGoalKind.DeckCount, Unit = AgentGoalUnit.Count, Direction = AgentGoalDirection.Decrease
                }],
                KnowledgeSource = AgentProvider.Local,
                ToolSettings = new AgentToolSettings { FeatureFlags = RoleFlags() },
                Providers = previewAddition
                    ? [new AgentProviderPermission
                    {
                        Provider = AgentProvider.Scryfall,
                        AllowedData = [AgentProviderData.CardId, AgentProviderData.CardName]
                    }]
                    : [],
                CanonicalCards = (canonicalNames ?? RoleTransport.Names)
                    .Where(entry => !previewAddition || deck.Any(card => card.CardId == entry.Key)).ToDictionary(entry => entry.Key,
                    entry => new AgentCommandRunSpec.CardIdentity { Name = entry.Value })
            };
            var specPath = System.IO.Path.Combine(Folder, "spec.json");
            var budgetPath = System.IO.Path.Combine(Folder, "budget.json");
            await File.WriteAllTextAsync(specPath, JsonSerializer.Serialize(spec, AgentCommandJson.Output), cancellationToken);
            await File.WriteAllTextAsync(budgetPath, """{"observations":10,"proposals":10,"acceptedRevisions":6,"durationMinutes":20}""",
                cancellationToken);
            string? GetEnvironment(string name) => name == "MTG_DATA_DIR" ? Folder : api?.GetEnvironment(name);
            ServiceProvider BuildCardServices() => BuildRoleServices(api, scryfall);

            var store = new AgentRunStore(Folder, this, api?.Clock ?? TimeProvider.System);
            AgentRunState state;
            string runId;
            if (api is null)
            {
                var session = new AgentCommandSession(GetEnvironment, TextReader.Null, TimeProvider.System, this,
                    observationFactory: null, unbudgetedCardResolutionServices: BuildCardServices);
                await session.InitAsync(specPath, budgetPath, Request, cancellationToken);
                state = Assert.IsType<AgentRunState>(Request.State);
                runId = Request.RunId!;
            }
            else
            {
                var root = new RootCommand
                {
                    AgentCommands.Build(GetEnvironment, api.Stdout, api.Stderr, TextReader.Null, api.Clock, this,
                        observationFactory: null, cardResolutionServices: BuildCardServices,
                        goalEvidenceProducerFactory: null, apiRoleServices: api.BuildServices)
                };
                Assert.Equal(0, await AgentToolCommandLine.InvokeAsync(root, ["agent", "init", specPath, budgetPath]));
                using var output = JsonDocument.Parse(api.Stdout.ToString());
                runId = output.RootElement.GetProperty("runId").GetString()!;
                state = AgentCommandException.Require(store.Open(runId));
            }

            if (!previewAddition)
            {
                Assert.Empty(state.RunSpec.Authorization.Providers);
            }

            return Assert.Single(state.BlobHashes
                .Select(hash => AgentRunCardCatalog.TryRead(
                    AgentCommandException.Require(store.ReadBlob(runId, hash))))
                .OfType<AgentRunCardCatalog>());
        }

        internal async Task<(AgentRunState State, JsonElement Preview)> PreviewAsync(RoleApi api, Guid add, Guid remove)
        {
            var store = new AgentRunStore(Folder, this, TimeProvider.System);
            var request = new AgentCommands.Request { RunId = Request.RunId, State = Request.State };
            using var input = new StringReader(JsonSerializer.Serialize(new
            {
                BaseRevisionId = request.State!.CurrentRevisionId,
                Adds = new[] { Card(add) },
                Removes = new[] { Card(remove) },
                Rationale = "Swap one card for another."
            }, AgentCommandJson.Output));
            var session = new AgentCommandSession(name => name == "MTG_DATA_DIR" ? Folder : api.GetEnvironment(name),
                input, TimeProvider.System, this, observationFactory: null,
                unbudgetedCardResolutionServices: () => BuildRoleServices(api), apiRoleServices: api.BuildServices);

            var preview = await session.PreviewAsync(request, CancellationToken.None);
            Assert.NotNull(preview);
            Assert.NotNull(request.PreviewId);
            return (AgentCommandException.Require(store.Open(request.RunId!)),
                JsonSerializer.SerializeToElement(preview, AgentCommandJson.Output));
        }

        internal AgentRunCardCatalog ReadExtension(AgentRunState state)
        {
            var store = new AgentRunStore(Folder, this, TimeProvider.System);
            var blob = AgentCommandException.Require(store.ReadBlob(Request.RunId!, Assert.Single(state.CatalogExtensionHashes)));
            return Assert.IsType<AgentRunCardCatalog>(AgentRunCardCatalog.TryRead(blob));
        }

        private Dictionary<string, bool> RoleFlags() => new()
        {
            [CutLabTagRoleMerger.OracleTagRolesFlagKey] = oracleTags
        };

        private ServiceProvider BuildRoleServices(RoleApi? api, ScriptedScryfall? scryfall = null)
        {
            CardHostsBuilt++;
            return AgentToolHost.Build(
                new AgentToolHostOptions(AgentKnowledgeSource.Local, Folder, AppContext.BaseDirectory, null),
                new AgentObservationRequestBudget(() => _transport), sealedFlags: RoleFlags(), needsLocalKnowledge: false,
                configureServices: services =>
                {
                    if (scryfall is not null)
                    {
                        services.AddSingleton<IScryfallCardResolver>(scryfall);
                    }

                    services.AddSingleton<IOracleTagRoleIndexProvider>(_ =>
                    {
                        onRoleAssignment?.Invoke();
                        return new RoleIndex();
                    }).AddSingleton<ILogger<CutLabAnalysisContextBuilder>>(
                        new CaptureLogger<CutLabAnalysisContextBuilder>(api?.Logs));
                });
        }

        AgentRunRootVolume IAgentRunRootProbe.GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;

        public void Dispose()
        {
            _transport.Dispose();
            ClearKnowledgePools();
            Directory.Delete(Folder, recursive: true);
        }

        internal void ClearKnowledgePools()
        {
            using var writable = new SqliteConnection(RelationalDatabaseConnection.FromSqlitePath(KnowledgePath).ConnectionString);
            using var readOnly = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = KnowledgePath,
                Mode = SqliteOpenMode.ReadOnly
            }.ToString());
            SqliteConnection.ClearPool(writable);
            SqliteConnection.ClearPool(readOnly);
        }
    }

    private sealed class RoleApi : IDisposable
    {
        private const string Key = "deckflow-role-key-canary";
        private readonly string _scenario;
        private readonly string _keyFolder = Directory.CreateTempSubdirectory("deckflow-role-key-").FullName;
        private readonly StubHandler _handler;
        private string KeyPath => System.IO.Path.Combine(_keyFolder, "role-api-path-canary.txt");
        private string SecretError => $"{Key}: {KeyPath}";

        internal RoleApi(string scenario)
        {
            _scenario = scenario;
            _handler = new StubHandler(RespondAsync);
            if (scenario != "missing-key-file")
            {
                File.WriteAllText(KeyPath, scenario switch
                {
                    "empty-key-file" => "",
                    "oversized-key-file" => Key + new string('x', 4096),
                    _ => Key
                });
            }
        }

        internal AgentRoleCategoryReaderTests.ManualClock Clock { get; } = new();
        internal StringWriter Stdout { get; } = new();
        internal StringWriter Stderr { get; } = new();
        internal ConcurrentQueue<string> Logs { get; } = new();
        internal IReadOnlyList<StubHandler.SentRequest> Requests => _handler.Requests;
        internal int HostsBuilt { get; private set; }

        internal string? GetEnvironment(string name) => name switch
        {
            "DECKFLOW_AGENT_SUPERVISED" when _scenario == "supervised" => "1",
            CategoryKnowledgeApiEnvironment.KeyFileEnvVar when _scenario is not ("no-key" or "old-local-no-key" or "http-no-key") => KeyPath,
            CategoryKnowledgeApiClientOptions.UrlEnvVar when _scenario is "http-key" or "http-no-key" => "http://www.deckflow.gg",
            CategoryKnowledgeApiClientOptions.UrlEnvVar => "https://deckflow.test",
            _ => null
        };

        internal ServiceProvider BuildServices(CategoryKnowledgeApiClientOptions options)
        {
            HostsBuilt++;
            return new ServiceCollection().AddSingleton<ICategoryKnowledgeReader>(_ =>
            {
                if (_scenario == "source-error")
                {
                    return new AgentRoleCategoryReaderTests.BatchSource((_, _) =>
                        throw new InvalidOperationException(SecretError, new IOException(SecretError)));
                }

                var pipeline = new ResiliencePipelineBuilder<RestResponse>().Build();
                return new CategoryKnowledgeHttpReader(options, new TestPipelineProvider((CategoryKnowledgeApiPipeline.Name, pipeline)),
                    new CategoryKnowledgeHealth(), new CaptureLogger<CategoryKnowledgeHttpReader>(Logs), _handler);
            }).BuildServiceProvider();
        }

        private Task<HttpResponseMessage> RespondAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (_scenario == "connection")
            {
                throw new HttpRequestException(SecretError);
            }

            if (_scenario == "hanging")
            {
                Clock.Advance(TimeSpan.FromSeconds(10));
                return new TaskCompletionSource<HttpResponseMessage>().Task.WaitAsync(cancellationToken);
            }

            var status = _scenario switch
            {
                "redirect" => HttpStatusCode.Redirect,
                "404" => HttpStatusCode.NotFound,
                "500" or "old-local-remote-error" => HttpStatusCode.InternalServerError,
                _ => HttpStatusCode.OK
            };
            var body = _scenario switch
            {
                "malformed" => SecretError,
                "null-list" => """{"Fixture Ramp":null}""",
                "null-entry" => """{"Fixture Ramp":[null]}""",
                _ => """{"Fixture Ramp":["Recursion"],"Fixture Ramp and Draw":["Recursion"]}"""
            };
            var response = new HttpResponseMessage(status) { Content = new StringContent(body) };
            if (status == HttpStatusCode.Redirect)
            {
                response.Headers.Location = new Uri("https://redirect.test/another-route");
            }

            return Task.FromResult(response);
        }

        internal void AssertBatchRequests()
        {
            Assert.All(Requests, request =>
            {
                Assert.Equal("POST", request.Method);
                Assert.Equal($"{CategoryKnowledgeApiRoutes.PathPrefix}/{CategoryKnowledgeApiRoutes.CategoriesForNames}", request.Path);
                Assert.Equal(Key, request.AgentKey);
            });
        }

        internal void AssertNoLeaks(Run run)
        {
            run.ClearKnowledgePools();
            var dataFolder = run.Folder;
            var runRoot = System.IO.Path.Combine(dataFolder, "agent-runs");
            Assert.NotEmpty(Directory.EnumerateFiles(runRoot, "*", SearchOption.AllDirectories));
            foreach (var text in new[] { Stdout.ToString(), Stderr.ToString() }.Concat(Logs))
            {
                AssertNoSecret(text);
            }

            foreach (var file in Directory.EnumerateFiles(dataFolder, "*", SearchOption.AllDirectories))
            {
                AssertNoSecret(file);
                using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                AssertNoSecret(reader.ReadToEnd());
            }
        }

        private void AssertNoSecret(string text)
        {
            Assert.DoesNotContain(Key, text);
            Assert.DoesNotContain(KeyPath, text);
            Assert.DoesNotContain(JsonEncodedText.Encode(KeyPath).ToString(), text);
        }

        public void Dispose()
        {
            _handler.Dispose();
            Stdout.Dispose();
            Stderr.Dispose();
            Directory.Delete(_keyFolder, recursive: true);
        }
    }

    private sealed class CaptureLogger<T>(ConcurrentQueue<string>? lines, LogLevel? level = null) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (level is null || level == logLevel)
            {
                lines?.Enqueue($"{formatter(state, exception)} {exception}");
            }
        }
    }

    private sealed class RoleIndex : IOracleTagRoleIndexProvider
    {
        public IReadOnlyList<string> GetRoles(Guid oracleId) => Index.Roles.GetValueOrDefault(oracleId) ?? [];

        public OracleTagRoleIndexLoadStatus LoadStatus => OracleTagRoleIndexLoadStatus.Loaded;
        public OracleTagRoleIndex Index { get; } = new(OracleTagRoleIndex.CurrentFormatVersion, "", "", 1,
            new Dictionary<Guid, IReadOnlyList<string>> { [OracleId] = [CutLabRoleKeys.Recursion] });
    }

    private sealed class RoleTransport(bool confirmMissing) : HttpMessageHandler
    {
        internal static readonly IReadOnlyDictionary<Guid, string> Names = new Dictionary<Guid, string>
        {
            [CommanderId] = "Fixture Commander",
            [Island] = "Island",
            [Ramp] = "Fixture Ramp",
            [TwoRoles] = "Fixture Ramp and Draw",
            [DoubleFaced] = "Fixture Removal // Fixture Land",
            [Unclassified] = "Fixture Blank",
            [Unverified] = "Fixture Missing"
        };

        internal int RequestCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            Assert.Equal("/cards/collection", request.RequestUri!.AbsolutePath);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var ids = body.RootElement.GetProperty("identifiers").EnumerateArray()
                .Select(identifier => identifier.GetProperty("id").GetGuid()).ToArray();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    data = ids.Where(id => confirmMissing || id != Unverified).Select(CreateCard).ToArray(),
                    not_found = ids.Where(id => !confirmMissing && id == Unverified).Select(id => new { id }).ToArray()
                })
            };
        }

        private static object CreateCard(Guid id) => new
        {
            id,
            name = Names[id],
            oracle_id = id == Unclassified ? OracleId.ToString("D") : null,
            type_line = id == CommanderId ? "Legendary Creature — Human"
                : id == Island ? "Basic Land — Island"
                : id == DoubleFaced ? "Sorcery // Land" : "Artifact",
            color_identity = new[] { "U" },
            legalities = new Dictionary<string, string> { ["commander"] = "legal" },
            layout = id == DoubleFaced ? "modal_dfc" : "normal",
            oracle_text = id == Ramp ? "{T}: Add {U}."
                : id == TwoRoles ? "{T}: Add {U}.\nDraw a card." : "",
            card_faces = id == DoubleFaced ? new[]
            {
                new { name = "Fixture Removal", type_line = "Sorcery", oracle_text = "Destroy target creature." },
                new { name = "Fixture Land", type_line = "Land", oracle_text = "{T}: Add {U}." }
            } : null
        };
    }
}
