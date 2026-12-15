using System.CommandLine;
using System.Net;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Modular;
using DeckFlow.Web.Services.Modular;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent.Fixtures;

internal sealed class AgentPreviewResolutionFixture(AgentMode mode = AgentMode.Tune) : IDisposable
{
    internal static readonly Guid AddedCard = Id(42);
    internal static readonly Guid OutsideCard = Id(43);
    internal const string ResolvedName = "Resolved Card";
    internal const string ProposalRationale = "Untrusted Input Name";

    private static readonly Guid Commander = Id(1);
    private static readonly Guid Land = Id(2);
    private readonly string _root = Directory.CreateTempSubdirectory("deckflow-preview-resolution-").FullName;
    private readonly Probe _probe = new();
    private readonly Facts _facts = new();
    private string _runId = null!;

    internal IReadOnlyList<AgentProviderData> ScryfallAllowedData { get; init; } =
        [AgentProviderData.CardName, AgentProviderData.CardId];

    internal int Requests { get; private set; }

    internal int? ProposalsAtFirstRequest { get; private set; }

    internal AgentRunState State => Session().Open(_runId);

    internal IReadOnlyDictionary<Guid, string> CatalogNames
    {
        get
        {
            var store = new AgentRunStore(_root, _probe, TimeProvider.System);
            return AgentCommandSession.ReadCatalog(store, Value(store.Open(_runId))).Names;
        }
    }

    internal bool ReturnMissingCard { set => _facts.ReturnMissingCard = value; }

    internal bool ReturnMismatchedId { set => _facts.ReturnMismatchedId = value; }

    internal int IdentityAttempts { set => _facts.IdentityAttempts = value; }

    internal async Task InitAsync()
    {
        var (specPath, budgetPath) = await WriteInitFilesAsync(
            [new AgentGoal { Kind = AgentGoalKind.DeckCount, Direction = AgentGoalDirection.Increase, Unit = AgentGoalUnit.Count }]);
        var request = new AgentCommands.Request();
        await Session().InitAsync(specPath, budgetPath, request, CancellationToken.None);
        _runId = request.RunId!;
    }

    internal async Task<(int Code, JsonElement Output)> InvokeInitAsync(AgentGoal goal)
    {
        var (specPath, budgetPath) = await WriteInitFilesAsync([goal]);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var root = new RootCommand
        {
            AgentCommands.Build(name => name == "MTG_DATA_DIR" ? _root : null, stdout, stderr, TextReader.Null,
                rootProbe: _probe, cardResolutionServices: () => BuildCardResolutionServices(null))
        };
        var code = await AgentToolCommandLine.InvokeAsync(root, ["agent", "init", specPath, budgetPath]);
        using var json = JsonDocument.Parse(stdout.ToString());
        return (code, json.RootElement.Clone());
    }

    private async Task<(string SpecPath, string BudgetPath)> WriteInitFilesAsync(IReadOnlyList<AgentGoal> goals)
    {
        var spec = new AgentCommandRunSpec
        {
            SchemaVersion = 1,
            Mode = mode,
            PoolMode = mode == AgentMode.Tune ? AgentPoolMode.ApprovedList : AgentPoolMode.OriginalOnly,
            ApprovedPool = mode == AgentMode.Tune ? [Card(Land, 99), Card(AddedCard)] : [],
            Commanders = [new AgentCommanderSlot { CardId = AgentPreviewResolutionFixture.Commander, Slot = 1 }],
            InitialDeck = [Card(AgentPreviewResolutionFixture.Commander, zone: AgentZone.CommandZone), Card(Land, mode == AgentMode.Tune ? 98 : 99)],
            Goals = goals,
            KnowledgeSource = AgentProvider.Local,
            Providers = ScryfallAllowedData.Count == 0
                ? []
                : [new AgentProviderPermission { Provider = AgentProvider.Scryfall, AllowedData = ScryfallAllowedData }],
            CanonicalCards = new Dictionary<Guid, AgentCommandRunSpec.CardIdentity>
            {
                [AgentPreviewResolutionFixture.Commander] = new() { Name = "Fixture Commander" },
                [Land] = new() { Name = "Island" }
            }
        };
        var specPath = System.IO.Path.Combine(_root, "spec.json");
        var budgetPath = System.IO.Path.Combine(_root, "budget.json");
        await File.WriteAllTextAsync(specPath, JsonSerializer.Serialize(spec, AgentCommandJson.Output));
        await File.WriteAllTextAsync(budgetPath, """{"observations":10,"proposals":10,"acceptedRevisions":6,"durationMinutes":20}""");
        return (specPath, budgetPath);
    }

    internal async Task<(string Id, JsonElement Data)> PreviewAsync(Guid cardId, bool removeLand = false)
    {
        var request = Request();
        using var input = new StringReader(JsonSerializer.Serialize(new
        {
            BaseRevisionId = request.State!.CurrentRevisionId,
            Adds = new[] { new { CardId = cardId, Quantity = 1, Zone = AgentZone.MainDeck } },
            Removes = removeLand ? new[] { Card(Land) } : [],
            Rationale = ProposalRationale
        }, AgentCommandJson.Output));
        var result = await Session(input).PreviewAsync(request, CancellationToken.None);
        return (request.PreviewId!, JsonSerializer.SerializeToElement(result, AgentCommandJson.Output));
    }

    internal void Apply(string previewId) => Session().Apply(Request(), previewId);

    internal JsonElement Finish() => JsonSerializer.SerializeToElement(Session().Finish(Request()), AgentCommandJson.Output);

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private AgentCommands.Request Request() => new() { RunId = _runId, State = State };

    private AgentCommandSession Session(TextReader? input = null) => new(
        name => name == "MTG_DATA_DIR" ? _root : null, input ?? TextReader.Null, TimeProvider.System, _probe,
        observationFactory: null, cardResolutionServices: BuildCardResolutionServices);

    private ServiceProvider BuildCardResolutionServices(AgentObservationRequestBudget? budget)
    {
        var services = new ServiceCollection()
            .AddSingleton<IAgentCommanderFacts>(_facts)
            .AddSingleton<IAgentCardFacts>(_facts)
            .AddSingleton<IModularCardLegalityResolver>(_facts);
        if (budget is not null)
        {
            services.AddSingleton<IHttpMessageHandlerBuilderFilter>(budget);
            services.AddHttpClient("scryfall-rest")
                .ConfigurePrimaryHttpMessageHandler(() => new Transport(this));
        }

        var provider = services.BuildServiceProvider();
        _facts.Http = provider.GetService<IHttpClientFactory>();
        return provider;
    }

    private sealed class Probe : IAgentRunRootProbe
    {
        /// <inheritdoc />
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }

    private sealed class Transport(AgentPreviewResolutionFixture fixture) : HttpMessageHandler
    {
        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (fixture.Requests++ == 0)
            {
                fixture.ProposalsAtFirstRequest = fixture.State.GetChargedCost().Proposals;
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private sealed class Facts : IAgentCommanderFacts, IAgentCardFacts, IModularCardLegalityResolver, IModularCardLegalityCatalog
    {
        internal IHttpClientFactory? Http { get; set; }
        internal int IdentityAttempts { get; set; } = 1;
        internal bool ReturnMissingCard { get; set; }
        internal bool ReturnMismatchedId { get; set; }

        /// <inheritdoc />
        public AgentCommanderFacts? GetFacts(Guid cardId) => cardId == AgentPreviewResolutionFixture.Commander
            ? new AgentCommanderFacts { TypeLine = "Legendary Creature — Human", OracleText = "", Keywords = [], FaceTexts = [] }
            : null;

        /// <inheritdoc />
        public async Task<IReadOnlyList<AgentCardFacts>?> ResolveAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
        {
            if (Http is not null)
            {
                for (var attempt = 0; attempt < IdentityAttempts; attempt++)
                {
                    await RequestAsync(cancellationToken);
                }
            }

            return ids.Select(id => id == AgentPreviewResolutionFixture.Commander ? new AgentCardFacts { CardId = id, Name = "Fixture Commander" }
                    : id == Land ? new AgentCardFacts { CardId = id, Name = "Island" }
                    : id == AddedCard && !ReturnMissingCard
                        ? new AgentCardFacts { CardId = ReturnMismatchedId ? OutsideCard : id, Name = ResolvedName, OracleText = "Do not persist" }
                        : null)
                .OfType<AgentCardFacts>().ToArray();
        }

        /// <inheritdoc />
        public Task<AgentCardRulings?> GetRulingsAsync(Guid canonicalId, CancellationToken cancellationToken) =>
            Task.FromResult<AgentCardRulings?>(null);

        /// <inheritdoc />
        public async Task<IModularCardLegalityCatalog> ResolveAsync(IReadOnlyList<string> names, CancellationToken cancellationToken)
        {
            if (Http is not null)
            {
                await RequestAsync(cancellationToken);
            }

            return this;
        }

        /// <inheritdoc />
        public ModularCardLegalityFacts? GetFacts(string normalizedCardName) => new()
        {
            ColorIdentity = [],
            IsBanned = false,
            IsSingletonExempt = normalizedCardName == AgentCommandCardCatalog.Normalize("Island")
        };

        private async Task RequestAsync(CancellationToken cancellationToken)
        {
            using var client = Http!.CreateClient("scryfall-rest");
            using var response = await client.GetAsync("https://api.scryfall.com/cards/collection", cancellationToken);
            response.EnsureSuccessStatusCode();
        }
    }
}
