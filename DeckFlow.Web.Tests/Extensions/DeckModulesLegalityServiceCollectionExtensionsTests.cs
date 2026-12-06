using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Modular;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.DependencyInjection;
using RestSharp;
using Xunit;

namespace DeckFlow.Web.Tests.Extensions;

/// <summary>Verifies Deck Modules legality lookup registration and kill-switch semantics.</summary>
public sealed class DeckModulesLegalityServiceCollectionExtensionsTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("0", true)]
    [InlineData("off", true)]
    [InlineData("false", false)]
    [InlineData("FALSE", false)]
    [InlineData(" false ", false)]
    public void IsLookupEnabled_ParsesTheKillSwitch(string? raw, bool expected)
    {
        Assert.Equal(expected, DeckModulesLegalityServiceCollectionExtensions.IsLookupEnabled(raw));
    }

    [Fact]
    public async Task AddDeckFlowDeckModulesLegalityServices_LookupEnabled_RegistersOneSingletonResolver()
    {
        var services = new ServiceCollection();
        var fake = new FakeScryfallCardResolver();
        services.AddLogging();
        services.AddSingleton<IScryfallCardResolver>(fake);
        services.AddDeckFlowDeckModulesLegalityServices(lookupEnabled: true);

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });
        var resolver = provider.GetRequiredService<IModularCardLegalityResolver>();
        Assert.Same(resolver, provider.GetRequiredService<IModularCardLegalityResolver>());
        Assert.Single(provider.GetServices<IModularCardLegalityResolver>());

        await resolver.ResolveAsync(["Sol Ring"]);
        Assert.Equal(1, fake.CollectionCallCount);
    }

    [Fact]
    public void AddDeckFlowDeckModulesLegalityServices_LookupDisabled_RegistersNoResolver()
    {
        var services = new ServiceCollection();
        services.AddDeckFlowDeckModulesLegalityServices(lookupEnabled: false);

        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(IModularCardLegalityResolver));
    }

    private sealed class FakeScryfallCardResolver : IScryfallCardResolver
    {
        public int CollectionCallCount { get; private set; }

        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(RestRequest request, CancellationToken cancellationToken)
        {
            CollectionCallCount++;
            return Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = HttpStatusCode.OK,
                Data = new ScryfallCollectionResponse([], []),
            });
        }

        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => throw new InvalidOperationException();

        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => throw new InvalidOperationException();

        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken)
            => throw new InvalidOperationException();
    }
}
