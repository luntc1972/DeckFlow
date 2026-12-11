using DeckFlow.Studio.Services;
using DeckFlow.Studio.Services.CreatorStyle;
using DeckFlow.Studio.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Studio.Tests;

internal sealed class ProfileLinkTestServices
{
    public FakeCreatorSourceStore Creators { get; } = new();
    public FakeCreatorIdentityResolver Resolver { get; } = new();
    public FakeCreatorProfileSourceStore Sources { get; } = new();
    public CreatorStyleTestStore Profiles { get; set; } = new();

    public void Register(IServiceCollection services)
    {
        var suppressions = new FakeCreatorSuppressionStore();
        services.AddLogging();
        services.AddSingleton(new CreatorManagementCoordinator(Creators, new FakeContentKbOrchestrator(), suppressions,
            TimeProvider.System, Resolver, new CreatorSuppressionGate(Resolver, suppressions)));
        services.AddSingleton(new CreatorProfileLinkService(Sources, Profiles, NullLogger<CreatorProfileLinkService>.Instance));
    }
}
