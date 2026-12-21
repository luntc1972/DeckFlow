using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Hosting.Http;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Scryfall.E2eStub;
using DeckFlow.Web.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using RestSharp;
using Xunit;

namespace DeckFlow.Web.Tests.Extensions;

[Collection("AdminEnvSerial")]
public sealed class E2eScryfallStubServiceCollectionExtensionsTests
{
    [Fact]
    public async Task AddDeckFlowE2eScryfallStub_DevelopmentWithStubValue_RoutesCollectionRequestToFixture()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDeckFlowHttpClients();
        services.AddDeckFlowE2eScryfallStub(new StubHostEnvironment(), "1");
        using var provider = services.BuildServiceProvider();

        Assert.IsType<E2eScryfallStubHandler>(GetPrimaryHandler(provider));
        using var httpClient = provider.GetRequiredService<IHttpClientFactory>().CreateClient("scryfall-rest");
        using var client = new RestClient(httpClient);
        var request = new RestRequest("cards/collection", Method.Post);
        request.AddJsonBody(new { identifiers = new[] { new { name = "Mana Crypt" } } });
        var response = await client.ExecuteAsync<ScryfallCollectionResponse>(request);

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Data);
        var card = Assert.Single(response.Data.Data);
        Assert.Equal("Mana Crypt", card.Name);
        Assert.Equal("banned", card.Legalities!["commander"]);
        Assert.Empty(response.Data.NotFound!);
    }

    [Theory]
    [InlineData("Production", "1")]
    [InlineData("Production", "true")]
    [InlineData("Production", "0")]
    [InlineData("Production", "maybe")]
    [InlineData("Staging", "1")]
    [InlineData("Staging", "true")]
    [InlineData("Staging", "0")]
    [InlineData("Staging", "maybe")]
    public void AddDeckFlowE2eScryfallStub_ProductionOrStagingWithStubValue_Throws(string environment, string value)
    {
        var services = CreateServices();
        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddDeckFlowE2eScryfallStub(new StubHostEnvironment { EnvironmentName = environment }, value));

        Assert.Contains("DECKFLOW_E2E_SCRYFALL_STUB", exception.Message);
        Assert.Contains(environment, exception.Message);
    }

    [Theory]
    [InlineData("Production", null)]
    [InlineData("Production", "")]
    [InlineData("Production", "   ")]
    [InlineData("Development", null)]
    [InlineData("Development", "")]
    [InlineData("Development", "   ")]
    public void AddDeckFlowE2eScryfallStub_WithoutStubValue_KeepsRealPrimaryHandler(string environment, string? value)
    {
        var services = CreateServices();
        services.AddDeckFlowE2eScryfallStub(new StubHostEnvironment { EnvironmentName = environment }, value);
        using var provider = services.BuildServiceProvider();

        Assert.False(provider.GetRequiredService<E2eScryfallStubStatus>().Active);
        Assert.IsNotType<E2eScryfallStubHandler>(GetPrimaryHandler(provider));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("true")]
    [InlineData("TRUE")]
    [InlineData(" 1 ")]
    public void AddDeckFlowE2eScryfallStub_DevelopmentWithStubValue_UsesStubPrimaryHandlerAndActiveStatus(string value)
    {
        var services = CreateServices();
        services.AddDeckFlowE2eScryfallStub(new StubHostEnvironment(), value);
        using var provider = services.BuildServiceProvider();

        Assert.True(provider.GetRequiredService<E2eScryfallStubStatus>().Active);
        Assert.IsType<E2eScryfallStubHandler>(GetPrimaryHandler(provider));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("false")]
    [InlineData("yes")]
    [InlineData("maybe")]
    public void AddDeckFlowE2eScryfallStub_DevelopmentWithUnrecognizedValue_Throws(string value)
    {
        var services = CreateServices();
        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddDeckFlowE2eScryfallStub(new StubHostEnvironment(), value));

        Assert.Contains("DECKFLOW_E2E_SCRYFALL_STUB", exception.Message);
        Assert.Contains(value.Trim(), exception.Message);
    }

    [Fact]
    public void AddDeckFlowE2eScryfallStub_PublicOverload_ReadsStubEnvironmentVariable()
    {
        using var scope = EnvScope.Set("DECKFLOW_E2E_SCRYFALL_STUB", "1");
        var services = CreateServices();
        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddDeckFlowE2eScryfallStub(new StubHostEnvironment { EnvironmentName = Environments.Production }));

        Assert.Contains("DECKFLOW_E2E_SCRYFALL_STUB", exception.Message);
        Assert.Contains(Environments.Production, exception.Message);
    }

    private static ServiceCollection CreateServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDeckFlowHttpClients();
        return services;
    }

    private static HttpMessageHandler GetPrimaryHandler(IServiceProvider provider)
    {
        var handler = provider.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler("scryfall-rest");
        while (handler is DelegatingHandler delegating)
        {
            handler = delegating.InnerHandler!;
        }

        return handler;
    }

    private sealed class StubHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "DeckFlow.Web.Tests";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
