using DeckFlow.Core.Content;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.Services.CreatorStyle;
using DeckFlow.Studio.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Studio.Tests;

internal sealed class ProfileLinkTestServices
{
    private readonly Lazy<CreatorDeckTestDatabase> _deckDatabase = new(() => new CreatorDeckTestDatabase());

    public FakeCreatorSourceStore Creators { get; init; } = new();
    public FakeCreatorIdentityResolver Resolver { get; init; } = new();
    public FakeCreatorProfileSourceStore Sources { get; } = new();
    public CreatorStyleTestStore Profiles { get; set; } = new();
    internal CreatorDeckTestDatabase DeckDatabase => _deckDatabase.Value;

    public void Register(IServiceCollection services, ICreatorSuppressionStore? suppressionStore = null)
    {
        var suppressions = suppressionStore ?? new FakeCreatorSuppressionStore();
        services.AddLogging();
        services.AddSingleton(_ => DeckDatabase);
        services.AddSingleton<ICreatorDeckCacheStore>(provider => provider.GetRequiredService<CreatorDeckTestDatabase>().Cache);
        services.AddSingleton<ICreatorDeckCurationStore>(provider => provider.GetRequiredService<CreatorDeckTestDatabase>().Cache);
        services.AddSingleton(new CreatorManagementCoordinator(Creators, new FakeContentKbOrchestrator(), suppressions,
            TimeProvider.System, Resolver, new CreatorSuppressionGate(Resolver, suppressions)));
        services.AddSingleton(new CreatorProfileLinkService(Sources, Profiles, NullLogger<CreatorProfileLinkService>.Instance));
    }
}
