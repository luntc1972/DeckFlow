using System.CommandLine;
using System.Net;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Web.Services.Discovery;
using DeckFlow.Web.Services.FeatureFlags;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Core.Tests.AgentTools;

internal sealed class DiscoverToolFixture : IDisposable, ICardDiscoveryService
{
    public StringWriter Stdout { get; } = new();
    public StringWriter Stderr { get; } = new();
    public CategoryKnowledgeHealth Health { get; } = new();
    public CardDiscoveryRequest? Request { get; private set; }
    public string ApiKey { get; set; } = "unit-test-only";
    public HttpStatusCode PreflightStatus { get; set; } = HttpStatusCode.OK;
    public int PreflightCalls { get; private set; }
    public Exception? Failure { get; set; }
    public Action<CategoryKnowledgeHealth>? DuringDiscovery { get; set; }
    public CardDiscoveryResult Result { get; set; } = new(["Kinnan, Bonder Prodigy"], ["G", "U"], "ramp", "id<=gu",
        [new DiscoveryCandidate("Llanowar Elves", "oracle-id", "printing-id", 1, "Creature — Elf Druid", "{T}: Add {G}.",
            ["G"], "legal", ["ramp"], ["classifier"], 4, 3, ["Mana dorks"])], 1,
        new Dictionary<string, int>(), false, ["search warning"]);

    public Task<int> InvokeAsync(string arguments, string input = "") => new RootCommand
    {
        AgentToolCommands.Build(BuildHost, name => name == "MTG_DATA_DIR" ? Path.GetTempPath() : name == "DECKFLOW_AGENT_API_KEY" ? ApiKey : null,
            Stdout, Stderr, new StringReader(input)),
    }.InvokeAsync(arguments);

    private ServiceProvider BuildHost(AgentToolHostOptions options)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IFeatureFlagStore, TestFlags>();
        services.AddSingleton<FeatureFlagCache>();
        services.AddSingleton<IFeatureFlagCache>(sp => sp.GetRequiredService<FeatureFlagCache>());
        services.AddSingleton<ICardDiscoveryService>(this);
        if (options.Api is not null)
        {
            services.AddSingleton<ICategoryKnowledgeHealth>(Health);
            services.AddCategoryKnowledgeApiPipeline();
            services.AddSingleton(sp => new CategoryKnowledgePreflight(options.Api,
                sp.GetRequiredService<Polly.Registry.ResiliencePipelineProvider<string>>(), Health, null,
                new PreflightHandler(() =>
                {
                    PreflightCalls++;
                    return PreflightStatus;
                })));
        }
        return services.BuildServiceProvider();
    }

    public Task<CardDiscoveryResult> DiscoverAsync(CardDiscoveryRequest request, CancellationToken cancellationToken = default)
    {
        Request = request;
        DuringDiscovery?.Invoke(Health);
        return Failure is null ? Task.FromResult(Result) : Task.FromException<CardDiscoveryResult>(Failure);
    }

    public void Dispose()
    {
        Stdout.Dispose();
        Stderr.Dispose();
    }

    private sealed class PreflightHandler(Func<HttpStatusCode> status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status()) { Content = new StringContent("{\"count\":0}") });
    }

    private sealed class TestFlags : IFeatureFlagStore
    {
        public Task<IReadOnlyDictionary<string, bool>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, bool>>(new Dictionary<string, bool> { ["test.enabled"] = true });
        public Task SetEnabledAsync(string key, bool enabled, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
