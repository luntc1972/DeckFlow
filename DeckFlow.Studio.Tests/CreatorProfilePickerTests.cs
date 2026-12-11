using Bunit;
using DeckFlow.Core.Content;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.Tests.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Studio.Tests;

public sealed class CreatorProfilePickerTests : BunitContext
{
    private readonly ProfileLinkTestServices _fixtures = new();

    public CreatorProfilePickerTests()
    {
        _fixtures.Creators.Seed(("Zed", "https://youtube.com/@Zed"), ("Alpha", "https://youtube.com/@Alpha"),
            ("Alias", "https://youtube.com/@Alias"));
        _fixtures.Resolver.Identities["Zed"] = new CreatorIdentity(" SAMPLE ", [], [], []);
        _fixtures.Resolver.Identities["Alias"] = new CreatorIdentity("sample", [], [], []);
        _fixtures.Resolver.Identities["Alpha"] = new CreatorIdentity("alpha", [], [], []);
        _fixtures.Sources.Sources["sample"] = new CreatorProfileSource
        {
            Slug = "sample",
            Platform = "moxfield",
            ProfileUsername = "saved-user",
            UpdatedUtc = DateTimeOffset.UtcNow,
        };
        _fixtures.Register(Services);
        Services.AddSingleton(CreatorProfileCoordinatorTests.Build());
    }

    [Theory]
    [InlineData("sample", "saved-user", "moxfield", "sample")]
    [InlineData("unknown", "", "archidekt", "")]
    public async Task QuerySlug_AppliesOnceAndPrefillsKnownSource(string slug, string username, string platform, string selected)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/creator-profile?slug={slug}");
        var page = Render<CreatorProfile>();
        page.WaitForAssertion(() => Assert.Equal(slug, page.Find("#creator-profile-slug").GetAttribute("value")));
        Assert.Equal(username, page.Find("#creator-profile-username").GetAttribute("value"));
        Assert.Equal(platform, page.Find("#creator-profile-platform").GetAttribute("value"));
        Assert.Equal(selected, page.Find("#creator-profile-saved-creator").GetAttribute("value"));
        Assert.Equal(new[] { "", "sample", "alpha" }, page.FindAll("#creator-profile-saved-creator option")
            .Select(option => option.GetAttribute("value")).ToArray());
        await page.InvokeAsync(() => page.Find("#creator-profile-slug").Change("manual"));
        await page.InvokeAsync(() => page.Find("#creator-profile-username").Change("edited"));
        await page.InvokeAsync(() => page.Find("#creator-profile-platform").Change("archidekt"));
        Assert.Equal("manual", page.Find("#creator-profile-slug").GetAttribute("value"));
        Assert.Equal("edited", page.Find("#creator-profile-username").GetAttribute("value"));
        Assert.Equal("archidekt", page.Find("#creator-profile-platform").GetAttribute("value"));
    }

    [Fact]
    public async Task Picker_PrefillsSourceAndPreservesFieldsForMissingSourceAndPlaceholder()
    {
        var page = Render<CreatorProfile>();
        await page.InvokeAsync(() => page.Find("#creator-profile-saved-creator").Change("sample"));
        page.WaitForAssertion(() => Assert.Equal("saved-user", page.Find("#creator-profile-username").GetAttribute("value")));
        Assert.Equal("sample", page.Find("#creator-profile-slug").GetAttribute("value"));
        Assert.Equal("moxfield", page.Find("#creator-profile-platform").GetAttribute("value"));
        await page.InvokeAsync(() => page.Find("#creator-profile-username").Change("edited"));
        await page.InvokeAsync(() => page.Find("#creator-profile-platform").Change("archidekt"));
        Assert.Equal("edited", page.Find("#creator-profile-username").GetAttribute("value"));
        Assert.Equal("archidekt", page.Find("#creator-profile-platform").GetAttribute("value"));
        await page.InvokeAsync(() => page.Find("#creator-profile-platform").Change("moxfield"));
        await page.InvokeAsync(() => page.Find("#creator-profile-saved-creator").Change("alpha"));
        Assert.Equal("alpha", page.Find("#creator-profile-slug").GetAttribute("value"));
        Assert.Equal("edited", page.Find("#creator-profile-username").GetAttribute("value"));
        Assert.Equal("moxfield", page.Find("#creator-profile-platform").GetAttribute("value"));
        await page.InvokeAsync(() => page.Find("#creator-profile-saved-creator").Change(""));
        Assert.Equal("alpha", page.Find("#creator-profile-slug").GetAttribute("value"));
        Assert.Equal("edited", page.Find("#creator-profile-username").GetAttribute("value"));
    }

    [Fact]
    public async Task SourceFailure_KeepsPickerAndFieldsAndLogsWarning()
    {
        _fixtures.Sources.ReadException = new InvalidOperationException("unavailable");
        var logger = new CreatorProfileCoordinatorTests.LevelLogger<CreatorProfileLinkService>();
        Services.AddSingleton(new CreatorProfileLinkService(_fixtures.Sources, _fixtures.Profiles, logger));
        var page = Render<CreatorProfile>();
        await page.InvokeAsync(() => page.Find("#creator-profile-username").Change("manual"));
        await page.InvokeAsync(() => page.Find("#creator-profile-platform").Change("moxfield"));
        await page.InvokeAsync(() => page.Find("#creator-profile-saved-creator").Change("sample"));
        page.WaitForAssertion(() => Assert.Equal(LogLevel.Warning, Assert.Single(logger.Levels)));
        Assert.Single(page.FindAll("#creator-profile-saved-creator"));
        Assert.Equal("sample", page.Find("#creator-profile-slug").GetAttribute("value"));
        Assert.Equal("manual", page.Find("#creator-profile-username").GetAttribute("value"));
        Assert.Equal("moxfield", page.Find("#creator-profile-platform").GetAttribute("value"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CreatorLoadFailure_HidesPickerAndTextPathStillRuns(bool resolverFails)
    {
        if (resolverFails)
        {
            _fixtures.Resolver.ThrowOn = "Zed";
            _fixtures.Resolver.ExceptionToThrow = new CreatorAliasConflictException("Zed", "other");
        }
        else
        {
            _fixtures.Creators.ReadException = new InvalidOperationException("unavailable");
        }

        var logger = new CreatorProfileCoordinatorTests.LevelLogger<CreatorProfile>();
        Services.AddSingleton<ILogger<CreatorProfile>>(logger);
        var page = Render<CreatorProfile>();
        Assert.Empty(page.FindAll("#creator-profile-saved-creator"));
        Assert.Equal(LogLevel.Warning, Assert.Single(logger.Levels));
        await page.InvokeAsync(() => page.Find("#creator-profile-slug").Change("manual"));
        await page.InvokeAsync(() => page.Find("#creator-profile-username").Change("user"));
        await page.InvokeAsync(() => page.Find("form").Submit());
        page.WaitForAssertion(() => Assert.Single(page.FindAll("#creator-profile-summary")));
    }
}
