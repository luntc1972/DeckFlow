using System;
using System.Net;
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
        var fake = new FakeScryfallLegalityResolver
        {
            Respond = (request, _, _) => Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = HttpStatusCode.OK,
                Data = new ScryfallCollectionResponse([], []),
            }),
        };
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
        Assert.Single(fake.Requests);
    }

    [Fact]
    public void AddDeckFlowDeckModulesLegalityServices_LookupDisabled_RegistersNoResolver()
    {
        var services = new ServiceCollection();
        services.AddDeckFlowDeckModulesLegalityServices(lookupEnabled: false);

        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(IModularCardLegalityResolver));
    }

}
