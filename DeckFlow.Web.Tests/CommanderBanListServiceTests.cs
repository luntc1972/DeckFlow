using System.Net.Http;
using DeckFlow.Core.Commander;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Tests the production registration for the embedded Commander named ban list.
/// </summary>
public sealed class CommanderBanListServiceTests
{
    [Fact]
    public async Task GetBannedCardsAsync_UsesSingletonEmbeddedCommanderRulesetProvider()
    {
        var services = new ServiceCollection();
        services.AddDeckFlowScryfallServices();
        using ServiceProvider provider = services.BuildServiceProvider();

        var rulesetProvider = provider.GetRequiredService<ICommanderRulesetProvider>();
        Assert.IsType<EmbeddedCommanderRulesetProvider>(rulesetProvider);
        Assert.Same(rulesetProvider, Assert.Single(provider.GetServices<ICommanderRulesetProvider>()));

        var service = provider.GetRequiredService<ICommanderBanListService>();
        IReadOnlyList<string> bannedCards = await service.GetBannedCardsAsync();
        Assert.Same(rulesetProvider.Ruleset.BanRuleset.NamedBans, bannedCards);
    }

    [Fact]
    public async Task GetBannedCardsAsync_ResolvesEmbeddedNamedBansWithoutHttpClient()
    {
        var services = new ServiceCollection();
        services.AddDeckFlowScryfallServices();
        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Null(provider.GetService<IHttpClientFactory>());
        var service = provider.GetRequiredService<ICommanderBanListService>();
        IReadOnlyList<string> bannedCards = await service.GetBannedCardsAsync();

        Assert.Equal(40, bannedCards.Count);
        Assert.Equal(CommanderBanRuleset.LoadEmbedded().NamedBans.AsEnumerable(), bannedCards);
        Assert.DoesNotContain("Lutri, the Spellchaser", bannedCards);
    }
}
