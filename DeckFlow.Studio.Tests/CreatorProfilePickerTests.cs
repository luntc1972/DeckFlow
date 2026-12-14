using Bunit;
using DeckFlow.Core.Content;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.Tests.ViewModels;
using DeckFlow.Studio.ViewModels;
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

    /// <summary>Verifies that the page invokes the coordinator and reloads the account list after adding.</summary>
    [Fact]
    public void CreatorProfilePage_AddAccount_CallsCoordinatorAndReloadsAccounts()
    {
        _fixtures.Sources.Sources["sample"] = _fixtures.Sources.Sources["sample"] with { DisplayName = "Sample Builder" };
        var page = RenderAccountPage();
        page.WaitForAssertion(() =>
        {
            Assert.Equal("Sample Builder", page.Find("#creator-profile-display-name").GetAttribute("value"));
            Assert.Contains("moxfield: saved-user", page.Find("#creator-profile-accounts").TextContent);
        });

        page.Find("#creator-profile-add-platform").Change("archidekt");
        page.Find("#creator-profile-add-username").Change("second-user");
        page.Find("#creator-profile-add-account").Click();

        page.WaitForAssertion(() =>
            Assert.Contains("archidekt: second-user", page.Find("#creator-profile-accounts").TextContent));
        var added = Assert.Single(_fixtures.Sources.AddedAccounts);
        Assert.Equal(("sample", "archidekt", "second-user"), (added.Slug, added.Platform, added.Username));
    }

    /// <summary>Verifies that a remove rejected by the coordinator is shown to the operator.</summary>
    [Fact]
    public async Task CreatorProfilePage_RemoveAccount_CallsCoordinatorAndShowsError()
    {
        await AddSecondaryAsync();
        var page = RenderAccountPage();
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("#creator-profile-accounts li button").Count));

        // Why: A stale rendered list can still offer removal after another tab removes the secondary.
        await _fixtures.Sources.RemoveAccountAsync("sample", "archidekt", "second-user");
        page.FindAll("#creator-profile-accounts li button")[0].Click();

        page.WaitForAssertion(() =>
        {
            Assert.Contains("A deck builder needs at least one account.", page.Find("#creator-profile-accounts [role='alert']").TextContent);
            Assert.Empty(page.FindAll("#creator-profile-accounts li button"));
        });
    }

    /// <summary>Verifies that Run submits the promoted primary after removing the old primary.</summary>
    [Fact]
    public async Task CreatorProfilePage_RemovePrimaryThenRun_KeepsPromotedPrimary()
    {
        await AddSecondaryAsync();
        var page = RenderAccountPage();
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("#creator-profile-accounts li button").Count));

        page.FindAll("#creator-profile-accounts li button")[0].Click();
        page.WaitForAssertion(() =>
        {
            Assert.Equal("second-user", page.Find("#creator-profile-username").GetAttribute("value"));
            Assert.Equal("archidekt", page.Find("#creator-profile-platform").GetAttribute("value"));
            Assert.Single(page.FindAll("#creator-profile-accounts li"));
        });
        Assert.Equal(("sample", "moxfield", "saved-user"), Assert.Single(_fixtures.Sources.RemovedAccounts));

        page.Find("form").Submit();

        page.WaitForAssertion(() => Assert.Single(page.FindAll("#creator-profile-summary")));
        var upsert = Assert.Single(_fixtures.Sources.Upserts);
        Assert.Equal(("archidekt", "second-user"), (upsert.Platform, upsert.ProfileUsername));
        Assert.Empty(_fixtures.Sources.ReplacedPrimaries);
    }

    /// <summary>Verifies that a failed re-measurement after removal shows the refresh message and the promoted primary.</summary>
    [Fact]
    public async Task CreatorProfilePage_RemovePrimary_RemeasureFails_ShowsRefreshMessage()
    {
        await AddSecondaryAsync();
        var coordinator = CreatorProfileCoordinatorTests.Build(
            store: _fixtures.Sources,
            measureFromCacheAsync: (_, _, _) => throw new InvalidOperationException("Measurement failed."));
        var page = RenderAccountPage(coordinator);
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll("#creator-profile-accounts li button").Count));

        page.FindAll("#creator-profile-accounts li button")[0].Click();

        page.WaitForAssertion(() =>
        {
            Assert.Contains(
                "The account was removed, but the profile could not be re-measured. Run the builder again to refresh it.",
                page.Find("#creator-profile-accounts [role='alert']").TextContent);
            Assert.DoesNotContain("saved-user", page.Find("#creator-profile-accounts").TextContent);
            Assert.Equal("second-user", page.Find("#creator-profile-username").GetAttribute("value"));
        });
        (string Slug, string Platform, string Username) removed = Assert.Single(_fixtures.Sources.RemovedAccounts);
        Assert.Equal("saved-user", removed.Username);
    }

    private IRenderedComponent<CreatorProfile> RenderAccountPage(CreatorProfileCoordinator? coordinator = null)
    {
        Services.AddSingleton(coordinator ?? CreatorProfileCoordinatorTests.Build(store: _fixtures.Sources));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/creator-profile?slug=sample");
        return Render<CreatorProfile>();
    }

    private Task AddSecondaryAsync() => _fixtures.Sources.AddAccountAsync(new CreatorProfileAccount
    {
        Slug = "sample",
        Platform = "archidekt",
        Username = "second-user",
        AddedUtc = DateTimeOffset.UnixEpoch,
    });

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
