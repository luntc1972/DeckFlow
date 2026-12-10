using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Http;
using Microsoft.AspNetCore.Hosting;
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
        var environment = new DeckFlow.CLI.CliWebHostEnvironment(options.ContentRoot);
        services.AddSingleton<IWebHostEnvironment>(_ => environment);
        services.AddDeckFlowToolServices();

        if (options.KnowledgeSource == AgentKnowledgeSource.Prod)
        {
            services.AddRemoteCategoryKnowledge(options.Api!);
        }
        else
        {
            services.AddDeckFlowCategoryKnowledge(environment);
            services.AddCategoryKnowledgeStore();
            services.AddCategoryKnowledgeRoleForwarding();
            services.AddSingleton<ICategoryObservationWriter, NoOpCategoryObservationWriter>();
        }

        return services.BuildServiceProvider();
    }
}
