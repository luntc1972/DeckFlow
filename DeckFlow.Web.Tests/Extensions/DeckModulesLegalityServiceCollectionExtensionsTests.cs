using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Modular;
using DeckFlow.Web.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RestSharp;
using Xunit;

namespace DeckFlow.Web.Tests.Extensions;

/// <summary>Verifies Deck Modules legality lookup registration and kill-switch semantics.</summary>
[Collection("AdminEnvSerial")]
public sealed class DeckModulesLegalityServiceCollectionExtensionsTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("   ", true)]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("1", true)]
    [InlineData("on", true)]
    [InlineData("YES", true)]
    [InlineData("enabled", true)]
    [InlineData("0", false)]
    [InlineData("off", false)]
    [InlineData(" OFF ", false)]
    [InlineData("no", false)]
    [InlineData("No", false)]
    [InlineData("disabled", false)]
    [InlineData("DISABLED", false)]
    [InlineData("false", false)]
    [InlineData("FALSE", false)]
    [InlineData(" false ", false)]
    [InlineData("maybe", true)]
    [InlineData("offline", true)]
    [InlineData("falsey", true)]
    public void IsLookupEnabled_ParsesTheKillSwitch(string? raw, bool expected)
    {
        Assert.Equal(expected, DeckModulesLegalityServiceCollectionExtensions.IsLookupEnabled(raw));
    }

    [Theory]
    [InlineData(null, "Enabled")]
    [InlineData("", "Enabled")]
    [InlineData("   ", "Enabled")]
    [InlineData("true", "Enabled")]
    [InlineData("True", "Enabled")]
    [InlineData("1", "Enabled")]
    [InlineData("on", "Enabled")]
    [InlineData("YES", "Enabled")]
    [InlineData("enabled", "Enabled")]
    [InlineData("false", "Disabled")]
    [InlineData("FALSE", "Disabled")]
    [InlineData(" false ", "Disabled")]
    [InlineData("0", "Disabled")]
    [InlineData("off", "Disabled")]
    [InlineData(" OFF ", "Disabled")]
    [InlineData("no", "Disabled")]
    [InlineData("No", "Disabled")]
    [InlineData("disabled", "Disabled")]
    [InlineData("DISABLED", "Disabled")]
    [InlineData("maybe", "Unrecognized")]
    [InlineData("offline", "Unrecognized")]
    [InlineData("falsey", "Unrecognized")]
    public void ParseLookupSwitch_EachSpelling_ReturnsExpectedState(string? raw, string expected)
    {
        Assert.Equal(expected, DeckModulesLegalityServiceCollectionExtensions.ParseLookupSwitch(raw).ToString());
    }

    [Fact]
    public async Task AddDeckFlowDeckModulesLegalityServices_UnrecognizedEnvValue_LogsOneWarningAtStartupAndKeepsLookupOn()
    {
        using var scope = EnvScope.Set(DeckModulesLegalityServiceCollectionExtensions.LookupEnvironmentVariable, "maybe");
        var logger = new FakeLogger<DeckModulesLookupSwitchWarningService>();
        using var host = new HostBuilder().ConfigureServices(services =>
        {
            services.AddSingleton<ILogger<DeckModulesLookupSwitchWarningService>>(logger);
            services.AddSingleton<IScryfallCardResolver>(new FakeScryfallLegalityResolver());
            services.AddDeckFlowDeckModulesLegalityServices();
        }).Build();

        try
        {
            Assert.Single(host.Services.GetServices<IModularCardLegalityResolver>());
            Assert.Single(host.Services.GetServices<IHostedService>(), service => service is DeckModulesLookupSwitchWarningService);
            Assert.Empty(logger.Entries);

            await host.StartAsync();

            var entry = Assert.Single(logger.Entries);
            Assert.Equal(LogLevel.Warning, entry.Level);
            Assert.Contains("maybe", entry.Message);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Theory]
    [InlineData("off")]
    [InlineData("true")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("   ")]
    public void AddDeckFlowDeckModulesLegalityServices_RecognizedOrBlankValue_RegistersNoWarningService(string? raw)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IScryfallCardResolver>(new FakeScryfallLegalityResolver());
        services.AddDeckFlowDeckModulesLegalityServices(raw);

        using var provider = services.BuildServiceProvider();
        Assert.DoesNotContain(provider.GetServices<IHostedService>(), service => service is DeckModulesLookupSwitchWarningService);
    }

    [Fact]
    public async Task DeckModulesLookupSwitchWarningService_ValueWithControlCharsAndLongText_LogsSanitizedTruncatedValue()
    {
        var logger = new FakeLogger<DeckModulesLookupSwitchWarningService>();
        var raw = "  a\r\n\t" + new string('b', 193) + " ";
        var service = new DeckModulesLookupSwitchWarningService(raw, logger);

        await service.StartAsync(default);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal("Deck Modules legality lookup switch DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP has unrecognized value a"
            + new string('b', 63) + "; lookup remains enabled", entry.Message);
        Assert.DoesNotContain("\r", entry.Message);
        Assert.DoesNotContain("\n", entry.Message);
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

    [Theory]
    [InlineData(true, null, true)]
    [InlineData(false, null, false)]
    [InlineData(null, "off", false)]
    [InlineData(null, "true", true)]
    [InlineData(null, "", true)]
    [InlineData(null, "maybe", true)]
    public void AddDeckFlowDeckModulesLegalityServices_RegistersOneStatusMatchingResolverRegistration(bool? lookupEnabled, string? raw, bool expected)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IScryfallCardResolver>(new FakeScryfallLegalityResolver());
        if (lookupEnabled.HasValue)
        {
            services.AddDeckFlowDeckModulesLegalityServices(lookupEnabled.Value);
        }
        else
        {
            services.AddDeckFlowDeckModulesLegalityServices(raw);
        }

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });
        var status = Assert.Single(provider.GetServices<DeckModulesLegalityLookupStatus>());
        Assert.Equal(expected, status.LookupEnabled);
        Assert.Equal(provider.GetServices<IModularCardLegalityResolver>().Any(), status.LookupEnabled);
    }

    [Fact]
    public void AddDeckFlowDeckModulesLegalityServices_LookupDisabled_RegistersNoResolver()
    {
        var services = new ServiceCollection();
        services.AddDeckFlowDeckModulesLegalityServices(lookupEnabled: false);

        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(IModularCardLegalityResolver));
    }

}
