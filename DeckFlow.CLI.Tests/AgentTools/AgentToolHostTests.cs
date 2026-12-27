using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Bracket;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Diffing;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Core.Tests.CategoryKnowledgeApi;
using DeckFlow.Core.Integration;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Goldfish;
using DeckFlow.Web.Services.Manabase;
using DeckFlow.Web.Services.Modular;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Polly.CircuitBreaker;
using Polly.Registry;
using System.CommandLine;
using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;
using DeckFlow.Core.Analysis.Comparison;
using DeckFlow.Core.Analysis.Packets;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class AgentToolHostTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string?> _environment = new[]
    {
        "MTG_DATA_DIR", "DECKFLOW_DATABASE_PROVIDER", "DECKFLOW_DATABASE_CONNECTION_STRING",
        "DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP"
    }.ToDictionary(name => name, Environment.GetEnvironmentVariable);

    public AgentToolHostTests() => Directory.CreateDirectory(_directory);

    [Theory]
    [InlineData(AgentKnowledgeSource.Prod)]
    [InlineData(AgentKnowledgeSource.Local)]
    public async Task Build_ResolvesAllEightToolServicesAndManabaseRun(AgentKnowledgeSource source)
    {
        await CreateKnowledgeAsync();
        using var provider = AgentToolHost.Build(Options(source));
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;
        Assert.NotNull(services.GetRequiredService<ICategorySuggestionService>());
        Assert.NotNull(services.GetRequiredService<ICommanderCategoryService>());
        Assert.NotNull(services.GetRequiredService<IDeckSyncService>());
        Assert.NotNull(services.GetRequiredService<IDeckComparisonService>());
        Assert.NotNull(services.GetRequiredService<IDeckAnalysisPacketService>());
        Assert.NotNull(services.GetRequiredService<ICutLabPageService>());
        Assert.IsType<CutLabRunService>(services.GetRequiredService<ICutLabRunService>());
        Assert.NotNull(services.GetRequiredService<ICutLabWhatifService>());
        Assert.NotNull(services.GetRequiredService<ICutLabExportService>());
        Assert.NotNull(services.GetRequiredService<IDeckConvertService>());
        Assert.NotNull(services.GetRequiredService<IBracketClassificationService>());
        Assert.NotNull(services.GetRequiredService<IManabaseRunService>());
    }

    [Theory]
    [InlineData(AgentKnowledgeSource.Prod)]
    [InlineData(AgentKnowledgeSource.Local)]
    public async Task Build_ResolvesCutLabAnalysisContextBuilderAndOracleTagRoleIndexProvider(AgentKnowledgeSource source)
    {
        await CreateKnowledgeAsync();
        using var provider = AgentToolHost.Build(Options(source));
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;

        Assert.NotNull(services.GetRequiredService<ICutLabAnalysisContextBuilder>());
        var oracleTagRoleIndex = services.GetRequiredService<IOracleTagRoleIndexProvider>();
        Assert.Same(oracleTagRoleIndex, provider.GetRequiredService<IOracleTagRoleIndexProvider>());
    }

    [Fact]
    public void Build_Prod_RegistersNoCategoryKnowledgeRepository()
    {
        using var provider = AgentToolHost.Build(Options(AgentKnowledgeSource.Prod));
        Assert.Null(provider.GetService<CategoryKnowledgeRepository>());
        Assert.Null(provider.GetService<ICategoryKnowledgeStore>());
    }

    [Theory]
    [InlineData(AgentKnowledgeSource.Prod)]
    [InlineData(AgentKnowledgeSource.Local)]
    public async Task Build_BothModes_ObservationWriterIsNoOp(AgentKnowledgeSource source)
    {
        await CreateKnowledgeAsync();
        using var provider = AgentToolHost.Build(Options(source));
        Assert.IsType<NoOpCategoryObservationWriter>(provider.GetRequiredService<ICategoryObservationWriter>());
    }

    [Fact]
    public void Build_Local_MissingKnowledgeDb_ThrowsUnavailableWithPath()
    {
        var exception = Assert.Throws<CategoryKnowledgeUnavailableException>(() => AgentToolHost.Build(Options(AgentKnowledgeSource.Local)));
        Assert.Equal(CategoryKnowledgeUnavailableReason.Unreachable, exception.Reason);
        Assert.Contains(Path.Combine(_directory, "category-knowledge.db"), exception.Message);
    }

    /// <summary>Checks that the one-argument factory honors the optional knowledge setting.</summary>
    [Fact]
    public void Build_OptionalLocalKnowledgeWithoutFile_BuildsWithoutCreatingFile()
    {
        var options = Options(AgentKnowledgeSource.Local) with { NeedsLocalKnowledge = false };

        using var provider = AgentToolHost.Build(options);

        Assert.IsType<NoOpCategoryObservationWriter>(provider.GetRequiredService<ICategoryObservationWriter>());
        Assert.IsType<AgentCommandKnowledgeReader>(provider.GetRequiredService<ICategoryKnowledgeReader>());
        Assert.Null(provider.GetService<ICategoryKnowledgeStore>());
        Assert.False(File.Exists(Path.Combine(_directory, "category-knowledge.db")));
    }

    [Fact]
    public void Build_OptionalLocalKnowledgeWithoutFile_ResolvesGoldfishServices()
    {
        var options = Options(AgentKnowledgeSource.Local) with { NeedsLocalKnowledge = false };

        using var provider = AgentToolHost.Build(options);
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;

        Assert.Same(options, services.GetRequiredService<AgentToolHostOptions>());
        Assert.NotNull(services.GetRequiredService<IGoldfishPodService>());
        Assert.Same(services.GetRequiredService<ICommanderSpellbookService>(),
            services.GetRequiredService<ICompleteComboLookup>());
        Assert.NotNull(services.GetRequiredService<IGoldfishSwapService>());
        Assert.NotNull(services.GetRequiredService<ISwapInteractionService>());
        Assert.NotNull(services.GetRequiredService<ISwapTestRunner>());
    }

    /// <summary>Checks that the sealed overload obeys its explicit knowledge requirement.</summary>
    [Fact]
    public void Build_SealedLocalKnowledgeRequiredWithOptionalProperty_ThrowsUnavailable()
    {
        var options = Options(AgentKnowledgeSource.Local) with { NeedsLocalKnowledge = false };

        var exception = Assert.Throws<CategoryKnowledgeUnavailableException>(() => AgentToolHost.Build(
            options, requestBudget: null, sealedFlags: new Dictionary<string, bool>(), needsLocalKnowledge: true));

        Assert.Equal(CategoryKnowledgeUnavailableReason.Unreachable, exception.Reason);
        Assert.Contains(Path.Combine(_directory, "category-knowledge.db"), exception.Message);
    }

    /// <summary>Checks that pasted decks reach their tool service with or without a knowledge file.</summary>
    [Theory]
    [InlineData("bracket", false)]
    [InlineData("compare", false)]
    [InlineData("diff", false)]
    [InlineData("bracket", true)]
    [InlineData("compare", true)]
    [InlineData("diff", true)]
    public async Task Tool_PastedDecksWithOptionalLocalKnowledge_ReachesToolService(string tool, bool existingKnowledge)
    {
        const string reachedService = "Reached the deck tool service.";
        if (existingKnowledge)
        {
            await CreateKnowledgeAsync();
        }

        var deckFile = Path.Combine(_directory, "deck.txt");
        await File.WriteAllTextAsync(deckFile, "1 Sol Ring");
        using var stdin = new StringReader("1 Island");
        using var stdout = new StringWriter();
        var (serviceType, args) = tool switch
        {
            "bracket" => (typeof(IBracketClassificationService), new[] { "--deck", "-" }),
            "compare" => (typeof(IDeckComparisonService),
                new[] { "--deck-a", "-", "--deck-b", deckFile, "--bracket-a", "3", "--bracket-b", "3" }),
            "diff" => (typeof(IDeckSyncService), new[] { "--moxfield", "-", "--archidekt", deckFile }),
            _ => throw new ArgumentOutOfRangeException(nameof(tool)),
        };
        var root = new RootCommand
        {
            AgentToolCommands.Build(options => AgentToolHost.Build(options, requestBudget: null,
                needsLocalKnowledge: options.NeedsLocalKnowledge, configureServices: services =>
                    services.AddScoped(serviceType, _ => throw new AgentToolInputException(reachedService))),
                (_, _) => Task.CompletedTask, _ => null, stdout, TextWriter.Null, stdin)
        };

        var exit = await AgentToolCommandLine.InvokeAsync(root,
            ["tool", tool, "--knowledge-source", "local", "--data-dir", _directory, .. args]);

        Assert.True(exit == AgentToolExitCodes.ToolError, $"Unexpected exit code {exit}. {stdout}");
        using var json = JsonDocument.Parse(stdout.ToString());
        var error = json.RootElement.GetProperty("error");
        Assert.Equal("input", error.GetProperty("code").GetString());
        Assert.Equal(reachedService, error.GetProperty("message").GetString());
        Assert.Equal(existingKnowledge, File.Exists(Path.Combine(_directory, "category-knowledge.db")));
    }

    /// <summary>Checks the required-knowledge command's behavior for both local database states.</summary>
    [Theory]
    [InlineData(false, AgentToolExitCodes.KnowledgeUnavailable)]
    [InlineData(true, AgentToolExitCodes.Ok)]
    public async Task CommanderCategories_LocalKnowledgeFileState_ReturnsExpectedExitCode(bool existingKnowledge, int expectedExit)
    {
        if (existingKnowledge)
        {
            await CreateKnowledgeAsync();
        }

        using var stdout = new StringWriter();
        var root = new RootCommand
        {
            AgentToolCommands.Build(options => AgentToolHost.Build(options, requestBudget: null,
                needsLocalKnowledge: options.NeedsLocalKnowledge), (_, _) => Task.CompletedTask, _ => null,
                stdout, TextWriter.Null, TextReader.Null)
        };

        var exit = await AgentToolCommandLine.InvokeAsync(root,
            ["tool", "commander-categories", "--commander", "Atraxa", "--knowledge-source", "local", "--data-dir", _directory]);

        Assert.True(exit == expectedExit, $"Expected exit code {expectedExit}, got {exit}. {stdout}");
        var knowledgePath = Path.Combine(_directory, "category-knowledge.db");
        Assert.Equal(existingKnowledge, File.Exists(knowledgePath));
        using var json = JsonDocument.Parse(stdout.ToString());
        Assert.Equal(existingKnowledge, json.RootElement.GetProperty("ok").GetBoolean());
        if (!existingKnowledge)
        {
            var error = json.RootElement.GetProperty("error");
            Assert.Equal("knowledge-unavailable", error.GetProperty("code").GetString());
            Assert.Equal($"local category-knowledge.db not found at {knowledgePath}", error.GetProperty("message").GetString());
        }
    }

    [Fact]
    public void Build_SetsMtgDataDirToResolvedValue()
    {
        using var provider = AgentToolHost.Build(Options(AgentKnowledgeSource.Prod));
        Assert.Equal(_directory, Environment.GetEnvironmentVariable("MTG_DATA_DIR"));
    }

    [Fact]
    public async Task Build_SpellbookService_IncludesAgentDetail()
    {
        using var provider = AgentToolHost.Build(Options(AgentKnowledgeSource.Prod), requestBudget: null,
            configureServices: services =>
            {
                services.UseIsolatedSpellbookPipeline();
                services.AddSingleton<ICanonicalCardNameResolver>(new FixtureCanonicalNames());
                services.AddHttpClient("commander-spellbook")
                    .ConfigurePrimaryHttpMessageHandler(() => new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"results":{"included":[]}}""", Encoding.UTF8, "application/json"),
                    }));
            });

        var spellbook = provider.GetRequiredService<ICommanderSpellbookService>();
        var result = await spellbook.FindCombosAsync(
            [new DeckEntry { Name = "Sol Ring", NormalizedName = "sol ring", Quantity = 1, Board = "mainboard" }]);

        Assert.Equal(0, result?.Truncation?.IncludedTotal);
    }

    /// <summary>Verifies that an open Spellbook circuit affects only the host that opened it.</summary>
    [Fact]
    public async Task Build_OpenSpellbookCircuit_DoesNotAffectFreshHost()
    {
        var failedRequests = 0;
        using var failingHost = BuildHost(_ =>
        {
            failedRequests++;
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        }, new ImmediateRetryClock());
        var failingTransport = Transport(failingHost);

        await Assert.ThrowsAsync<HttpRequestException>(() => failingTransport.PostJsonAsync("{}", CancellationToken.None));
        await Assert.ThrowsAsync<HttpRequestException>(() => failingTransport.PostJsonAsync("{}", CancellationToken.None));
        await Assert.ThrowsAnyAsync<BrokenCircuitException>(() => failingTransport.PostJsonAsync("{}", CancellationToken.None));
        Assert.Equal(10, failedRequests);

        await Assert.ThrowsAnyAsync<BrokenCircuitException>(() => failingTransport.PostJsonAsync("{}", CancellationToken.None));
        Assert.Equal(10, failedRequests);

        using var healthyHost = BuildHost(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        });
        Assert.Equal("{}", await Transport(healthyHost).PostJsonAsync("{}", CancellationToken.None));

        ServiceProvider BuildHost(Func<HttpRequestMessage, HttpResponseMessage> respond, TimeProvider? clock = null) =>
            AgentToolHost.Build(Options(AgentKnowledgeSource.Prod), requestBudget: null, configureServices: services =>
            {
                services.UseIsolatedSpellbookPipeline(clock);
                services.AddHttpClient("commander-spellbook")
                    .ConfigurePrimaryHttpMessageHandler(() => new StubHandler(respond));
            });

        static CommanderSpellbookTransport Transport(IServiceProvider host) => new(
            () => host.GetRequiredService<IHttpClientFactory>().CreateClient("commander-spellbook"),
            host.GetRequiredService<ResiliencePipelineProvider<string>>());
    }

    /// <summary>Keeps the breaker clock fixed while dispatching retry delays immediately.</summary>
    private sealed class ImmediateRetryClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            base.CreateTimer(callback, state,
                dueTime == TimeSpan.FromSeconds(10) || dueTime == Timeout.InfiniteTimeSpan
                    ? Timeout.InfiniteTimeSpan
                    : TimeSpan.Zero,
                period);
    }

    private sealed class FixtureCanonicalNames : ICanonicalCardNameResolver
    {
        public Task<IReadOnlyDictionary<string, string>> ResolveCanonicalNamesAsync(
            IReadOnlyList<string> cardNames, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(cardNames.ToDictionary(name => name, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Build_ClearsDatabaseProviderOverrides()
    {
        Environment.SetEnvironmentVariable("DECKFLOW_DATABASE_PROVIDER", "Postgres");
        Environment.SetEnvironmentVariable("DECKFLOW_DATABASE_CONNECTION_STRING", "invalid-test-connection");
        using var provider = AgentToolHost.Build(Options(AgentKnowledgeSource.Prod));
        Assert.Null(Environment.GetEnvironmentVariable("DECKFLOW_DATABASE_PROVIDER"));
        Assert.Null(Environment.GetEnvironmentVariable("DECKFLOW_DATABASE_CONNECTION_STRING"));
        await provider.GetRequiredService<IFeatureFlagStore>().GetAllAsync();
        Assert.True(File.Exists(Path.Combine(_directory, "feedback.db")));
    }

    [Theory]
    [InlineData(AgentKnowledgeSource.Prod)]
    [InlineData(AgentKnowledgeSource.Local)]
    public async Task Build_RegistersNoWebHostEnvironment(AgentKnowledgeSource source)
    {
        await CreateKnowledgeAsync();
        using var provider = AgentToolHost.Build(Options(source));
        Assert.Null(provider.GetService<IWebHostEnvironment>());
    }

    [Theory]
    [InlineData(AgentKnowledgeSource.Prod)]
    [InlineData(AgentKnowledgeSource.Local)]
    public async Task Build_ResolvesBundledDataProvidersFromContentRoot(AgentKnowledgeSource source)
    {
        await CreateKnowledgeAsync();
        using var provider = AgentToolHost.Build(Options(source));
        Assert.NotNull(provider.GetRequiredService<IRoleFloorBaselineProvider>());
        Assert.NotNull(provider.GetRequiredService<ICommanderStapleProvider>());
        Assert.NotNull(provider.GetRequiredService<ICedhLandBaselineProvider>());
        Assert.NotNull(provider.GetRequiredService<IManabaseBaselineProvider>());
        Assert.NotNull(provider.GetRequiredService<IEdhrecCommanderThemeService>());
    }

    [Fact]
    public async Task Build_Local_ResolvesCategoryKnowledgeStoreAndRepository()
    {
        await CreateKnowledgeAsync();
        using var provider = AgentToolHost.Build(Options(AgentKnowledgeSource.Local));
        Assert.NotNull(provider.GetRequiredService<ICategoryKnowledgeStore>());
        Assert.NotNull(provider.GetRequiredService<CategoryKnowledgeRepository>());
    }

    [Fact]
    public async Task Host_ComposesLegalityServices_SameSwitchAsWeb()
    {
        Environment.SetEnvironmentVariable("DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP", "on");
        using (var enabled = AgentToolHost.Build(Options(AgentKnowledgeSource.Prod)))
        {
            Assert.NotNull(enabled.GetRequiredService<IModularCardLegalityResolver>());
        }

        Environment.SetEnvironmentVariable("DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP", "unexpected-test-value");
        using (var unrecognized = AgentToolHost.Build(Options(AgentKnowledgeSource.Prod)))
        {
            Assert.NotNull(unrecognized.GetRequiredService<IModularCardLegalityResolver>());
        }

        var logs = string.Join("\n", Directory.EnumerateFiles(Path.Combine(_directory, "logs"), "agent-tools-*.log")
            .Select(File.ReadAllText));
        Assert.Contains("has unrecognized value", logs);
        Assert.Contains("unexpected-test-value", logs);
        Assert.Contains("lookup remains enabled", logs);

        Environment.SetEnvironmentVariable("DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP", "off");
        using var disabled = AgentToolHost.Build(Options(AgentKnowledgeSource.Prod));
        Assert.Null(disabled.GetService<IModularCardLegalityResolver>());
        var commanderId = new Guid("00000000-0000-0000-0000-000000000001");
        var landId = new Guid("00000000-0000-0000-0000-000000000002");
        var deck = new AgentCardQuantity[]
        {
            new()
            {
                CardId = commanderId,
                Quantity = 1,
                Zone = AgentZone.CommandZone
            },
            new()
            {
                CardId = landId,
                Quantity = 99,
                Zone = AgentZone.MainDeck
            }
        };
        var spec = new AgentRunSpec
        {
            Mode = AgentMode.Trim,
            Commanders =
            [
                new AgentCommanderSlot
                {
                    CardId = commanderId,
                    Slot = 1
                }
            ],
            Pool = new AgentPoolSeal
            {
                Mode = AgentPoolMode.OriginalOnly,
                OriginalEntries = deck,
                Entries = deck,
                RemovalsOnly = true
            }
        };
        var names = new Dictionary<Guid, string>
        {
            [commanderId] = "Commander",
            [landId] = "Island"
        };
        var validator = await AgentValidationComposition.CreateValidatorAsync(
            disabled, new KnownCommanderFacts(commanderId), names.Values.ToArray());
        var result = validator.Validate(spec, deck, names);

        Assert.Equal(AgentDeckValidationStatus.BlockedUnknown, result.Status);
        Assert.Contains(result.Unknowns, issue => issue.Reason == AgentDeckValidationReason.LegalityUnknown);
        Assert.DoesNotContain(result.Unknowns, issue => issue.Reason == AgentDeckValidationReason.CommanderEligibilityUnknown);
    }

    private sealed class KnownCommanderFacts(Guid commanderId) : IAgentCommanderFacts
    {
        public AgentCommanderFacts? GetFacts(Guid cardId) => cardId == commanderId
            ? new AgentCommanderFacts
            {
                TypeLine = "Legendary Creature — Human",
                OracleText = "",
                Keywords = [],
                FaceTexts = []
            }
            : null;
    }

    [Fact]
    public void ContentRoot_ContainsBundledBaselineData()
    {
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "Data", "manabase-baseline", "latest.json")));
    }

    private AgentToolHostOptions Options(AgentKnowledgeSource source) => new(
        source, _directory, AppContext.BaseDirectory,
        source == AgentKnowledgeSource.Prod
            ? new CategoryKnowledgeApiClientOptions { BaseUrl = new Uri("https://example.invalid"), ApiKey = "unit-test-only" }
            : null);

    private Task CreateKnowledgeAsync() =>
        new CategoryKnowledgeRepository(Path.Combine(_directory, "category-knowledge.db")).EnsureSchemaAsync();

    public void Dispose()
    {
        foreach (var variable in _environment)
        {
            Environment.SetEnvironmentVariable(variable.Key, variable.Value);
        }

        // SQLite retains pooled connections after disposal, locking temp databases on Windows.
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, true);
    }
}
