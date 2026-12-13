using DeckFlow.Studio.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Studio.Tests;

internal static class HarvestSessionTestSupport
{
    public static void AddHarvestSessionState(this IServiceCollection services)
    {
        services.AddScoped<HarvestSessionState>();
        services.AddScoped<VideoExclusionCoordinator>();
    }

    public static void AssertEligibilityBumped(this HarvestSessionState state, int initialVersion)
        => Assert.Equal(initialVersion + 1, state.Version);
}
