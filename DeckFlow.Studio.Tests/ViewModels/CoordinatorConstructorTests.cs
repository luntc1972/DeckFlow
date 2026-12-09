using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Orchestration;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.Services.CreatorStyle;
using DeckFlow.Studio.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Studio.Tests;

/// <summary>Tests constructor dependency guards for Studio coordinators.</summary>
public sealed class CoordinatorConstructorTests
{
    [Theory]
    [InlineData("creatorStore")]
    [InlineData("maintenanceOrchestrator")]
    [InlineData("suppressionStore")]
    [InlineData("timeProvider")]
    [InlineData("resolver")]
    [InlineData("suppressionGate")]
    public void CreatorManagementCoordinator_NullDependency_ThrowsWithParamName(string parameterName)
    {
        var suppressions = new FakeCreatorSuppressionStore();
        var resolver = new FakeCreatorIdentityResolver();
        var gate = new CreatorSuppressionGate(resolver, suppressions);

        Assert.Throws<ArgumentNullException>(parameterName, () => new CreatorManagementCoordinator(
            parameterName == "creatorStore" ? null! : new FakeCreatorSourceStore(),
            parameterName == "maintenanceOrchestrator" ? null! : new FakeContentKbOrchestrator(),
            parameterName == "suppressionStore" ? null! : suppressions,
            parameterName == "timeProvider" ? null! : TimeProvider.System,
            parameterName == "resolver" ? null! : resolver,
            parameterName == "suppressionGate" ? null! : gate));
    }

    [Theory]
    [InlineData("privateKbRootProvider")]
    [InlineData("orchestrator")]
    [InlineData("indexStore")]
    [InlineData("options")]
    [InlineData("deriver")]
    [InlineData("suppressionFilter")]
    [InlineData("timeProvider")]
    [InlineData("logger")]
    public void PublishCoordinator_NullDependency_ThrowsWithParamName(string parameterName)
    {
        Assert.Throws<ArgumentNullException>(parameterName, () => new PublishCoordinator(
            parameterName == "privateKbRootProvider" ? null! : new StudioPrivateKbRootProvider(null, null),
            parameterName == "orchestrator" ? null! : new FakeContentKbOrchestrator(),
            parameterName == "indexStore" ? null! : new FakeContentSiteIndexStore(),
            parameterName == "options" ? null! : new ContentKbOrchestratorOptions { ArtifactRoot = Path.Combine(Path.GetTempPath(), "content-kb") },
            parameterName == "deriver" ? null! : new PublishStateDeriver(),
            parameterName == "suppressionFilter" ? null! : new CreatorSuppressionRowFilter(new FakeCreatorSuppressionStore(), new FakeCreatorIdentityResolver()),
            parameterName == "timeProvider" ? null! : TimeProvider.System,
            parameterName == "logger" ? null! : NullLogger<PublishCoordinator>.Instance));
    }
}
