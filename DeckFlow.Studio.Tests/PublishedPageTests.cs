using Bunit;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Tests;

public sealed class PublishedPageTests : BunitContext
{
    [Fact]
    public void Published_MissingRoot_RendersConfigurationGuidance()
    {
        Services.AddSingleton<IPrivateKbRootProvider>(new StudioPrivateKbRootProvider(null, null));
        Services.AddSingleton<PublishedArtifactCatalog>();

        var cut = Render<Published>();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("DECKFLOW_KB_ROOT", cut.Markup);
            Assert.Contains("content-kb", cut.Markup);
        });
    }
}
