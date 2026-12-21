using System.CommandLine;
using DeckFlow.Core.Commander;
using System.Net;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Web.Services.FeatureFlags;
using Microsoft.Extensions.DependencyInjection;
using DeckFlow.Core.Integration;

namespace DeckFlow.Core.Tests.AgentTools;

internal sealed class AgentToolTestHost : IDisposable
{
    private ServiceProvider? _provider;

    public Task<int> InvokeAsync<TService>(string arguments, TService service, TextWriter stdout, TextReader? stdin = null)
        where TService : class => new RootCommand
        {
            AgentToolCommands.Build(_ => BuildHost(service), (_, _) => Task.CompletedTask, name => name == "MTG_DATA_DIR" ? Path.GetTempPath() : null,
                stdout, new StringWriter(), stdin ?? new StringReader("1 Sol Ring")),
        }.InvokeAsync(arguments);

    private ServiceProvider BuildHost<TService>(TService service) where TService : class
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ICommanderRulesetProvider, EmbeddedCommanderRulesetProvider>();
        services.AddSingleton<TService>(service);
        _provider = services.BuildServiceProvider();
        return _provider;
    }

    public CategoryKnowledgeHealth Health { get; } = new();
    public string ApiKey { get; set; } = "unit-test-only";
    public HttpStatusCode PreflightStatus { get; set; } = HttpStatusCode.OK;
    public int PreflightCalls { get; private set; }

    public Task<int> InvokeWithKnowledgeAsync<TService>(string arguments, TService service,
        TextWriter stdout, TextWriter stderr, TextReader stdin) where TService : class => new RootCommand
        {
            AgentToolCommands.Build(options => BuildKnowledgeHost(service, options),
                (provider, token) => provider.GetRequiredService<FeatureFlagCache>().StartAsync(token),
                name => name == "MTG_DATA_DIR" ? Path.GetTempPath() : name == "DECKFLOW_AGENT_API_KEY" ? ApiKey : null,
                stdout, stderr, stdin),
        }.InvokeAsync(arguments);

    private ServiceProvider BuildKnowledgeHost<TService>(TService service, AgentToolHostOptions options) where TService : class
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IFeatureFlagStore>(new FakeFeatureFlagStore(new Dictionary<string, bool> { ["test.enabled"] = true }));
        services.AddSingleton<FeatureFlagCache>();
        services.AddSingleton<IFeatureFlagCache>(sp => sp.GetRequiredService<FeatureFlagCache>());
        services.AddSingleton<TService>(service);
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
        _provider = services.BuildServiceProvider();
        return _provider;
    }

    private sealed class PreflightHandler(Func<HttpStatusCode> status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status()) { Content = new StringContent("{\"count\":0}") });
    }

    public void Dispose() => _provider?.Dispose();
}
