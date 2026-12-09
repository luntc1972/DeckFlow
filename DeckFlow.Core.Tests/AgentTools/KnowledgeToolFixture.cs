using System.CommandLine;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.FeatureFlags;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Core.Tests.AgentTools;

internal sealed class KnowledgeToolFixture : IDisposable, ICommanderCategoryService, ICategorySuggestionService
{
    public StringWriter Stdout { get; } = new();
    public StringWriter Stderr { get; } = new();
    public CategorySuggestionRequest? Request { get; private set; }
    public string? Commander { get; private set; }
    public AgentToolHostOptions? Options { get; private set; }
    public string? ApiKey { get; set; }
    public int PreflightCalls { get; private set; }
    public bool Disposed { get; private set; }
    public CommanderCategoryResult CommanderResult { get; set; } = new("X", [], [], 0, CardDeckTotals.Empty);
    public CategorySuggestionResult SuggestionResult { get; set; } = CategorySuggestionResult.Empty("Card");
    public Exception? Failure { get; set; }

    public Task<int> InvokeAsync(string arguments, string input = "") => new RootCommand
    {
        AgentToolCommands.Build(BuildHost, name => name == "MTG_DATA_DIR" ? Path.GetTempPath() : name == "DECKFLOW_AGENT_API_KEY" ? ApiKey : null,
            Stdout, Stderr, new StringReader(input)),
    }.InvokeAsync(arguments);

    private ServiceProvider BuildHost(AgentToolHostOptions options)
    {
        Options = options;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IFeatureFlagStore, EmptyFlags>();
        services.AddSingleton<FeatureFlagCache>();
        services.AddSingleton<IFeatureFlagCache>(sp => sp.GetRequiredService<FeatureFlagCache>());
        services.AddScoped<ICommanderCategoryService>(_ => this);
        services.AddScoped<ICategorySuggestionService>(_ => this);
        if (options.Api is not null)
        {
            var health = new CategoryKnowledgeHealth();
            services.AddSingleton<ICategoryKnowledgeHealth>(health);
            services.AddCategoryKnowledgeApiPipeline();
            services.AddSingleton(sp => new CategoryKnowledgePreflight(options.Api,
                sp.GetRequiredService<Polly.Registry.ResiliencePipelineProvider<string>>(), health, null,
                new PreflightHandler(() => PreflightCalls++)));
        }
        return services.BuildServiceProvider();
    }

    public Task<CommanderCategoryResult> LookupAsync(string commanderName, CancellationToken cancellationToken = default, bool includeProcessedDeckCount = true)
    {
        Commander = commanderName;
        return Failure is null ? Task.FromResult(CommanderResult with { CommanderName = commanderName }) : Task.FromException<CommanderCategoryResult>(Failure);
    }

    public Task<CategorySuggestionResult> SuggestAsync(CategorySuggestionRequest request, CancellationToken cancellationToken = default)
    {
        Request = request;
        return Failure is null ? Task.FromResult(SuggestionResult) : Task.FromException<CategorySuggestionResult>(Failure);
    }

    public void Dispose()
    {
        Disposed = true;
        SqliteConnection.ClearAllPools();
    }

    private sealed class PreflightHandler(Action onRequest) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            onRequest();
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
        }
    }

    private sealed class EmptyFlags : IFeatureFlagStore
    {
        public Task<IReadOnlyDictionary<string, bool>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, bool>>(new Dictionary<string, bool> { ["test.enabled"] = true });
        public Task SetEnabledAsync(string key, bool enabled, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
