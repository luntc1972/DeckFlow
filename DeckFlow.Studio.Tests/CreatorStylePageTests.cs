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
    public async Task CreatorStylePage_RendersFormAndPacketOutput()
    {
        var packets = new CreatorStyleTestPackets();
        Register(packets, "control", "second");
        var page = Render<CreatorStyle>();
        Assert.Equal("Commander", page.Find("#format").GetAttribute("value"));
        Assert.Contains(page.FindAll("#creator-slug option"), option => option.GetAttribute("value") == "control");
        Assert.Contains(page.FindAll("#creator-slug option"), option => option.GetAttribute("value") == "second");
        Assert.Empty(page.FindAll(".alert-warning"));
        await page.EventAsync(() => page.Find("#creator-slug").Change("control"));
        await page.EventAsync(() => page.Find("#deck-text").Change("1 Sol Ring"));
        await page.EventAsync(() => page.Find("form").Submit());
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
    public async Task CreatorStylePage_PublicUrlWithNotice_PostsUrlAndShowsArtifact()
    {
        var packets = new CreatorStyleTestPackets { Result = CreatorStyleTestPackets.Packet("Profile unavailable.") };
        Register(packets, "control");
        var page = Render<CreatorStyle>();
        await page.EventAsync(() => page.Find("#creator-slug").Change("control"));
        await page.EventAsync(() => page.Find("#deck-source").Change("PublicUrl"));
        await page.EventAsync(() => page.Find("#deck-url").Change("https://example.test/deck"));
        await page.EventAsync(() => page.Find("form").Submit());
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
        var cut = Render<CreatorStyle>();
        cut.WaitForAssertion(() => Assert.DoesNotContain("Working", cut.Markup));
        Assert.DoesNotContain(Microsoft.Extensions.Logging.LogLevel.Error, logger.Levels);
    }

    [Fact]
    public void CreatorStylePage_InitialLoadFails_ShowsErrorAndLogsOnce()
    {
        Register(new CreatorStyleTestPackets());
        var logger = new DeckFlow.Studio.Tests.ViewModels.CreatorProfileCoordinatorTests.LevelLogger<CreatorStyle>();
        Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<CreatorStyle>>(logger);
        Services.AddSingleton<ICreatorStyleProfileStore>(new CreatorStyleTestStore
        {
            Load = _ => throw new InvalidOperationException("Store unavailable."),
        });
        var cut = Render<CreatorStyle>();
        cut.WaitForAssertion(() => Assert.Contains("Could not load creator style profiles. Try again.", cut.Markup));
        Assert.Equal([Microsoft.Extensions.Logging.LogLevel.Error], logger.Levels);
    }

    [Fact]
    public async Task CreatorStylePage_Dispose_CancelsInFlightLoad()
    {
        Register(new CreatorStyleTestPackets());
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Services.AddSingleton<ICreatorStyleProfileStore>(new CreatorStyleTestStore
        {
            Load = async token =>
            {
                started.SetResult(token);
                using var registration = token.Register(() => canceled.TrySetResult());
                await canceled.Task;
                token.ThrowIfCancellationRequested();
                return [];
            },
        });
        var cut = Render<CreatorStyle>();
        var token = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cut.InvokeAsync(() => cut.Instance.Dispose());
        await canceled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(token.IsCancellationRequested);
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
