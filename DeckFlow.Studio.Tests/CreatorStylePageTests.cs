using Bunit;
using DeckFlow.Core.Content;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services.CreatorStyle;
using DeckFlow.Studio.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Tests;

public sealed class CreatorStylePageTests : BunitContext
{
    [Fact]
    public void CreatorStylePage_RendersFormAndPacketOutput()
    {
        var packets = new CreatorStyleTestPackets();
        Register(packets, "control", "second");
        var page = Render<CreatorStyle>();
        Assert.Equal("Commander", page.Find("#format").GetAttribute("value"));
        Assert.Contains(page.FindAll("#creator-slug option"), option => option.GetAttribute("value") == "control");
        Assert.Contains(page.FindAll("#creator-slug option"), option => option.GetAttribute("value") == "second");
        Assert.Empty(page.FindAll(".alert-warning"));
        page.Find("#creator-slug").Change("control");
        page.Find("#deck-text").Change("1 Sol Ring");
        page.Find("form").Submit();
        page.WaitForAssertion(() => Assert.Contains("packet text", page.Find("pre").TextContent));
        Assert.Equal("Commander", Assert.Single(packets.Requests).Format);
    }

    [Fact]
    public void CreatorStylePage_EmptyCorpus_RendersNoticeAndForm()
    {
        Register(new CreatorStyleTestPackets());
        var page = Render<CreatorStyle>();
        Assert.Equal(CreatorStyleCoordinator.NoProfilesSeededMessage, page.Find(".alert-warning").TextContent);
        Assert.Single(page.FindAll("#creator-slug option"));
        Assert.Single(page.FindAll("#deck-text"));
    }

    [Fact]
    public void CreatorStylePage_PublicUrlWithNotice_PostsUrlAndShowsArtifact()
    {
        var packets = new CreatorStyleTestPackets { Result = CreatorStyleTestPackets.Packet("Profile unavailable.") };
        Register(packets, "control");
        var page = Render<CreatorStyle>();
        page.Find("#creator-slug").Change("control");
        page.Find("#deck-source").Change("PublicUrl");
        page.Find("#deck-url").Change("https://example.test/deck");
        page.Find("form").Submit();
        page.WaitForAssertion(() => Assert.Equal("Profile unavailable.", page.Find(".alert-warning").TextContent));
        Assert.Contains("packet text", page.Find("pre").TextContent);
        Assert.Equal("https://example.test/deck", Assert.Single(packets.Requests).DeckSource);
    }

    [Fact]
    public void CreatorStylePage_InitialLoadCanceled_DoesNotLogError()
    {
        Register(new CreatorStyleTestPackets(), "control");
        var logger = new DeckFlow.Studio.Tests.ViewModels.CreatorProfileCoordinatorTests.LevelLogger<CreatorStyle>();
        Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<CreatorStyle>>(logger);
        Services.AddSingleton<ICreatorSuppressionGate>(new FakeCreatorSuppressionGate(new FakeCreatorSuppressionStore { ReadException = new OperationCanceledException() }));
        Render<CreatorStyle>();
        Assert.DoesNotContain(Microsoft.Extensions.Logging.LogLevel.Error, logger.Levels);
    }

    private void Register(CreatorStyleTestPackets packets, params string[] slugs)
    {
        Services.AddLogging();
        Services.AddSingleton<ICreatorStyleProfileStore>(new CreatorStyleTestStore(slugs));
        Services.AddSingleton<ICreatorStylePacketService>(packets);
        Services.AddSingleton<ICreatorSuppressionGate>(new FakeCreatorSuppressionGate(new FakeCreatorSuppressionStore()));
        Services.AddScoped<CreatorStyleCoordinator>();
    }
}
