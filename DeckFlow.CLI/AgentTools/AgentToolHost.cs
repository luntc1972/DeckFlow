using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Http;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace DeckFlow.CLI.AgentTools;

internal static class AgentToolHost
{
    public static ServiceProvider Build(AgentToolHostOptions options)
    {
        var dataDir = options.DataDir;
        var knowledgePath = Path.Combine(dataDir, "category-knowledge.db");
        if (options.KnowledgeSource == AgentKnowledgeSource.Local && !File.Exists(knowledgePath))
        {
            throw new CategoryKnowledgeUnavailableException(
                CategoryKnowledgeUnavailableReason.Unreachable,
                $"local category-knowledge.db not found at {knowledgePath}");
        }

        Environment.SetEnvironmentVariable("MTG_DATA_DIR", dataDir);
        Environment.SetEnvironmentVariable("DECKFLOW_DATABASE_PROVIDER", null);
        Environment.SetEnvironmentVariable("DECKFLOW_DATABASE_CONNECTION_STRING", null);

        var services = new ServiceCollection();
        services.AddSingleton(options);
        services.AddLogging(builder => builder.AddSerilog(
            new LoggerConfiguration()
                .WriteTo.File(Path.Combine(dataDir, "logs", "agent-tools-.log"),
                    rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14)
                .CreateLogger(), dispose: true));
        services.AddMemoryCache();
        services.AddDeckFlowHttpClients();
        services.AddDeckFlowResiliencePipelines();
        services.AddDeckFlowScryfallServices();
        services.AddCliFeatureFlags();
        services.AddDeckFlowToolServices(options.ContentRoot);

        if (options.KnowledgeSource == AgentKnowledgeSource.Prod)
        {
            services.AddRemoteCategoryKnowledge(options.Api!);
        }
        else
        {
            services.AddDeckFlowCategoryKnowledge(options.ContentRoot);
            services.AddCategoryKnowledgeStore(options.ContentRoot);
            services.AddCategoryKnowledgeRoleForwarding();
            services.AddSingleton<ICategoryObservationWriter, NoOpCategoryObservationWriter>();
        }

        return services.BuildServiceProvider();
    }
}
