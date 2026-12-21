using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Knowledge;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.CommanderCategoryNorms;
using DeckFlow.Core.Integration;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Polly.Registry;
using RestSharp;
using Xunit;

namespace DeckFlow.Core.Tests.CategoryKnowledgeApi;

public sealed class RemoteCategoryKnowledgeRegistrationTests
{
    private static readonly CategoryKnowledgeApiClientOptions Options = new()
    {
        BaseUrl = new Uri("http://deckflow.test"),
        ApiKey = "registration-test-key",
    };

    [Fact]
    public void AddRemoteCategoryKnowledge_ResolvesHttpReaderNoOpWriterAndHealth()
    {
        using var provider = BuildProvider();

        Assert.IsType<CategoryKnowledgeHttpReader>(provider.GetRequiredService<ICategoryKnowledgeReader>());
        Assert.IsType<NoOpCategoryObservationWriter>(provider.GetRequiredService<ICategoryObservationWriter>());
        Assert.Same(provider.GetRequiredService<ICategoryKnowledgeHealth>(), provider.GetRequiredService<ICategoryKnowledgeHealth>());
        Assert.NotNull(provider.GetRequiredService<CategoryKnowledgePreflight>());
    }

    [Fact]
    public void AddRemoteCategoryKnowledge_DoesNotRegisterHarvestRoles()
    {
        var services = new ServiceCollection().AddRemoteCategoryKnowledge(Options);

        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(ICategoryKnowledgeStore));
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(IHarvestJobStore));
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(IHarvestStatsStore));
    }

    [Fact]
    public void CommanderCategoryService_ResolvesAgainstRemoteRegistration()
    {
        using var provider = BuildProvider(services => services.AddSingleton<ICommanderCategoryService, CommanderCategoryService>());

        Assert.IsType<CommanderCategoryService>(provider.GetRequiredService<ICommanderCategoryService>());
    }

    [Fact]
    public void AddRemoteCategoryKnowledge_CoexistsWithDeckFlowResiliencePipelines()
    {
        using var provider = BuildProvider(services => services.AddDeckFlowResiliencePipelines());
        var pipelines = provider.GetRequiredService<ResiliencePipelineProvider<string>>();

        Assert.NotNull(pipelines.GetPipeline<RestResponse>("scryfall"));
        Assert.NotNull(pipelines.GetPipeline<RestResponse>(CategoryKnowledgeApiPipeline.Name));
        Assert.NotNull(pipelines.GetPipeline<RestResponse>(CategoryKnowledgeApiPipeline.PreflightName));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void FromEnvironment_MissingKey_ThrowsNamingVariable(string? key)
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => CategoryKnowledgeApiClientOptions.FromEnvironment(name => name == "DECKFLOW_AGENT_API_KEY" ? key : null));

        Assert.Contains("DECKFLOW_AGENT_API_KEY", ex.Message);
    }

    [Fact]
    public void FromEnvironment_NoUrl_DefaultsToDeckflowGg()
    {
        var options = CategoryKnowledgeApiClientOptions.FromEnvironment(name => name == "DECKFLOW_AGENT_API_KEY" ? "k1" : null);

        Assert.Equal(new Uri("https://www.deckflow.gg"), options.BaseUrl);
        Assert.Equal("k1", options.ApiKey);
    }

    [Fact]
    public void FromEnvironment_KeyWithSurroundingWhitespace_IsTrimmed()
    {
        var options = CategoryKnowledgeApiClientOptions.FromEnvironment(name => name == "DECKFLOW_AGENT_API_KEY" ? " k1\n" : null);

        Assert.Equal("k1", options.ApiKey);
    }

    [Fact]
    public void FromEnvironment_CustomUrl_IsUsed()
    {
        var options = CategoryKnowledgeApiClientOptions.FromEnvironment(name => name switch
        {
            "DECKFLOW_AGENT_API_KEY" => "k1",
            "DECKFLOW_AGENT_API_URL" => "http://localhost:5000",
            _ => null,
        });

        Assert.Equal(new Uri("http://localhost:5000"), options.BaseUrl);
    }

    [Theory]
    [InlineData("not a url")]
    [InlineData("ftp://deckflow.gg")]
    public void FromEnvironment_InvalidUrl_ThrowsNamingVariable(string url)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => CategoryKnowledgeApiClientOptions.FromEnvironment(name => name switch
        {
            "DECKFLOW_AGENT_API_KEY" => "k1",
            "DECKFLOW_AGENT_API_URL" => url,
            _ => null,
        }));

        Assert.Contains("DECKFLOW_AGENT_API_URL", ex.Message);
    }

    [Fact]
    public async Task NoOpWriter_PersistObservedCategories_Completes()
    {
        var writer = new NoOpCategoryObservationWriter(NullLogger<NoOpCategoryObservationWriter>.Instance);

        await writer.PersistObservedCategoriesAsync("test", "Sol Ring", new[] { "Ramp" });
        await writer.MarkUrlDeckProcessedAsync("123", "Atraxa", metadata: null);
        await writer.RejectUrlDeckAsync("archidekt", "123", "Atraxa", metadata: null, skipReason: "test");
        var persisted = await writer.PersistUrlImportDeckAsync("https://archidekt.com/decks/123", Array.Empty<DeckFlow.Core.Models.DeckEntry>());

        Assert.False(persisted.Archived);
    }

    [Fact]
    public async Task SwallowedTimeout_StillTripsLatch()
    {
        var handler = new StubHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK);
        });
        using var provider = BuildProvider();
        var health = provider.GetRequiredService<ICategoryKnowledgeHealth>();
        using var reader = new CategoryKnowledgeHttpReader(
            Options,
            provider.GetRequiredService<ResiliencePipelineProvider<string>>(),
            health,
            logger: null,
            handler);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var norms = new CommanderCategoryNormsProvider(
            new CommanderCategoryService(reader),
            reader,
            cache,
            NullLogger<CommanderCategoryNormsProvider>.Instance,
            TimeSpan.FromMilliseconds(200));

        var result = await norms.GetNormsAsync("Atraxa, Praetors' Voice");

        Assert.Null(result);
        Assert.True(health.HasFailed);
    }

    private static ServiceProvider BuildProvider(Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection().AddLogging();
        configure?.Invoke(services);
        services.AddRemoteCategoryKnowledge(Options);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
