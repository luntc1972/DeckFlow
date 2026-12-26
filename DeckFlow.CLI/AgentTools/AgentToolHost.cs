using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Knowledge;
using DeckFlow.Hosting.Http;
using DeckFlow.Web.Extensions;
using DeckFlow.CLI.Agent;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Core.Integration;
using DeckFlow.Web.Services.Modular;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Polly.Registry;
using Serilog;
using DeckFlow.Core.Knowledge.Discovery;

namespace DeckFlow.CLI.AgentTools;

internal static class AgentToolHost
{
    public static ServiceProvider Build(AgentToolHostOptions options) =>
        Build(options, requestBudget: null, needsLocalKnowledge: options.NeedsLocalKnowledge);

    internal static ServiceProvider Build(AgentToolHostOptions options, AgentObservationRequestBudget? requestBudget,
        IReadOnlyDictionary<string, bool>? sealedFlags = null, bool needsLocalKnowledge = true,
        Action<IServiceCollection>? configureServices = null,
        IReadOnlyList<IReadOnlyList<string>>? proofTargets = null)
    {
        var dataDir = options.DataDir;
        var knowledgePath = Path.Combine(dataDir, "category-knowledge.db");
        var localKnowledgeMissing = options.KnowledgeSource == AgentKnowledgeSource.Local && !File.Exists(knowledgePath);
        if (needsLocalKnowledge && localKnowledgeMissing)
        {
            throw new CategoryKnowledgeUnavailableException(
                CategoryKnowledgeUnavailableReason.Unreachable,
                $"local category-knowledge.db not found at {knowledgePath}");
        }

        var services = new ServiceCollection();
        services.AddSingleton(options);
        if (sealedFlags is null)
        {
            Environment.SetEnvironmentVariable("MTG_DATA_DIR", dataDir);
            Environment.SetEnvironmentVariable("DECKFLOW_DATABASE_PROVIDER", null);
            Environment.SetEnvironmentVariable("DECKFLOW_DATABASE_CONNECTION_STRING", null);
            services.AddLogging(builder => builder.AddSerilog(
                new LoggerConfiguration()
                    .WriteTo.File(Path.Combine(dataDir, "logs", "agent-tools-.log"),
                        rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14)
                    .CreateLogger(), dispose: true));
            services.AddCliFeatureFlags();
        }
        else
        {
            services.AddLogging();
            services.AddSingleton<IFeatureFlagCache>(new AgentCommandFeatureFlags(sealedFlags));
        }
        services.AddMemoryCache();
        services.AddDeckFlowHttpClients();
        if (requestBudget is not null)
        {
            services.AddSingleton<IHttpMessageHandlerBuilderFilter>(requestBudget);
        }

        services.AddDeckFlowResiliencePipelines();
        services.AddDeckFlowScryfallServices(includeAgentDetail: true, proofTargets: proofTargets);
        if (requestBudget is not null)
        {
            services.AddSingleton<ICardDiscoveryProvider, AgentObservationDiscoveryProvider>();
        }
        services.AddDeckFlowDeckModulesLegalityServices();
        services.AddDeckFlowToolServices(options.ContentRoot);

        if (options.KnowledgeSource == AgentKnowledgeSource.Prod)
        {
            services.AddRemoteCategoryKnowledge(options.Api!);
            if (requestBudget is not null)
            {
                services.AddSingleton<ICategoryKnowledgeReader>(provider => new CategoryKnowledgeHttpReader(
                    options.Api!, provider.GetRequiredService<ResiliencePipelineProvider<string>>(),
                    provider.GetRequiredService<ICategoryKnowledgeHealth>(), provider.GetService<ILogger<CategoryKnowledgeHttpReader>>(),
                    requestBudget.CreateCategoryHandler()));
                services.AddSingleton(provider => new CategoryKnowledgePreflight(
                    options.Api!, provider.GetRequiredService<ResiliencePipelineProvider<string>>(),
                    provider.GetRequiredService<ICategoryKnowledgeHealth>(), provider.GetService<ILogger<CategoryKnowledgePreflight>>(),
                    requestBudget.CreateCategoryHandler()));
            }
        }
        else if (sealedFlags is not null || localKnowledgeMissing)
        {
            services.AddSingleton<ICategoryKnowledgeReader>(new AgentCommandKnowledgeReader(knowledgePath));
            services.AddSingleton<ICategoryObservationWriter, NoOpCategoryObservationWriter>();
        }
        else
        {
            services.AddDeckFlowCategoryKnowledge(options.ContentRoot);
            services.AddCategoryKnowledgeStore(options.ContentRoot);
            services.AddCategoryKnowledgeRoleForwarding();
            services.AddSingleton<ICategoryObservationWriter, NoOpCategoryObservationWriter>();
        }

        configureServices?.Invoke(services);
        var provider = services.BuildServiceProvider();
        // The bare CLI provider has no hosted-service lifecycle. Reuse the Web warning,
        // which logs synchronously and returns a completed task, without starting other services.
        var warning = provider.GetServices<IHostedService>().OfType<DeckModulesLookupSwitchWarningService>().SingleOrDefault();
        warning?.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
        return provider;
    }
}
