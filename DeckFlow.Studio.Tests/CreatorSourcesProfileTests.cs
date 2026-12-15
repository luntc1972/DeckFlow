using Bunit;
using DeckFlow.Core.Content;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Studio.Tests;

public sealed class CreatorSourcesProfileTests : BunitContext
{
    private readonly ProfileLinkTestServices _fixtures = new();
    private readonly FakeCreatorSuppressionStore _suppressions = new();
    private static readonly DateTimeOffset Timestamp = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    public CreatorSourcesProfileTests()
    {
        _fixtures.Creators.Seed(("Empty", "https://youtube.com/@Empty"), ("Saved", "https://youtube.com/@Saved"),
            ("Measured", "https://youtube.com/@Measured"), ("Hidden", "https://youtube.com/@Hidden"));
        _fixtures.Resolver.Identities["Empty"] = new CreatorIdentity(" EMPTY / + ", [], [], []);
        _fixtures.Sources.Sources["saved"] = Source("saved");
        _fixtures.Sources.Sources["measured"] = Source("measured");
        _fixtures.Profiles = new CreatorStyleTestStore
        {
            Load = _ => Task.FromResult<IReadOnlyList<CreatorStyleProfileSummary>>([new CreatorStyleProfileSummary
            {
                Slug = "measured", Platform = "moxfield", MinDecks = 10, UpdatedUtc = Timestamp,
            }]),
        };
        _fixtures.Register(Services, _suppressions);
        Services.AddSingleton<IContentSourceStore>(new FakeContentSourceStore());
    }

    [Fact]
    public async Task ProfileColumn_ShowsThreeStatesAndEncodedLinksAndNoLinkForSuppressedCreator()
    {
        await _suppressions.SuppressAsync("hidden", [], "test", Timestamp, null);
        var page = Render<CreatorSources>();
        page.WaitForAssertion(() => Assert.DoesNotContain("Loading creators", page.Markup));
        Assert.Equal("Profile", page.FindAll("thead th")[4].TextContent.Trim());
        var rows = page.FindAll("tbody tr");
        var empty = rows.Single(row => row.Children[0].TextContent == "Empty");
        Assert.Contains("—", empty.Children[4].TextContent);
        Assert.Equal("Build profile", empty.QuerySelector("a")!.TextContent);
        Assert.Equal("creator-profile?slug=empty%20%2F%20%2B", empty.QuerySelector("a")!.GetAttribute("href"));
        var saved = rows.Single(row => row.Children[0].TextContent == "Saved");
        Assert.Contains("moxfield: saved-user", saved.Children[4].TextContent);
        Assert.Equal("Update profile", saved.QuerySelector("a")!.TextContent);
        var measured = rows.Single(row => row.Children[0].TextContent == "Measured");
        Assert.Contains("measured 2026-12-10", measured.Children[4].TextContent);
        Assert.Equal("Update profile", measured.QuerySelector("a")!.TextContent);
        var hidden = rows.Single(row => row.Children[0].TextContent == "Hidden");
        Assert.Equal("—", hidden.Children[4].TextContent.Trim());
        Assert.Null(hidden.Children[4].QuerySelector("a"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ProfileStoreFailure_RendersDashesWithoutLinks(bool sourceFails)
    {
        if (sourceFails)
        {
            _fixtures.Sources.ReadException = new InvalidOperationException("unavailable");
        }
        else
        {
            Services.AddSingleton(new CreatorProfileLinkService(_fixtures.Sources,
                new CreatorStyleTestStore { Load = _ => throw new InvalidOperationException("unavailable") },
                NullLogger<CreatorProfileLinkService>.Instance));
        }

        var page = Render<CreatorSources>();
        page.WaitForAssertion(() => Assert.DoesNotContain("Loading creators", page.Markup));
        foreach (var row in page.FindAll("tbody tr"))
        {
            Assert.Equal("—", row.Children[4].TextContent.Trim());
            Assert.Null(row.Children[4].QuerySelector("a"));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReloadFailure_ClearsPreviouslyLoadedLinks(bool resolverFails)
    {
        var page = Render<CreatorSources>();
        page.WaitForAssertion(() => Assert.Equal(4, page.FindAll("a[href^='creator-profile?slug=']").Count));
        if (resolverFails)
        {
            _fixtures.Resolver.ThrowOn = "Saved";
            _fixtures.Resolver.ExceptionToThrow = new CreatorAliasConflictException("Saved", "other");
        }
        else
        {
            _fixtures.Creators.ReadException = new InvalidOperationException("unavailable");
        }

        await page.InvokeAsync(() => page.Find("#creatorName").Change("New"));
        await page.InvokeAsync(() => page.Find("#creatorRef").Change("https://youtube.com/@New"));
        page.WaitForAssertion(() => Assert.False(page.Find("button.btn-primary").HasAttribute("disabled")));
        await page.InvokeAsync(() => page.Find("button.btn-primary").Click());
        page.WaitForAssertion(() =>
        {
            Assert.Contains(resolverFails ? "Could not load canonical creator slugs." : "Could not load creators.", page.Markup);
            Assert.Empty(page.FindAll("a[href^='creator-profile?slug=']"));
        });
        foreach (var row in page.FindAll("tbody tr"))
        {
            Assert.Equal("—", row.Children[4].TextContent.Trim());
        }
    }

    /// <summary>Verifies that a measured builder shows its accounts alongside the measurement date.</summary>
    [Fact]
    public async Task CreatorSources_ProfileColumn_MeasuredBuilder_ShowsAccountsAndDate()
    {
        _fixtures.Sources.Sources["measured"] = Source("measured") with
        {
            Platform = "archidekt",
            ProfileUsername = "alice",
        };
        await _fixtures.Sources.AddAccountAsync(new CreatorProfileAccount
        {
            Slug = "measured",
            Platform = "moxfield",
            Username = "alice2",
            AddedUtc = Timestamp,
        });

        var page = Render<CreatorSources>();

        page.WaitForAssertion(() =>
        {
            var measured = page.FindAll("tbody tr").Single(row => row.Children[0].TextContent == "Measured");
            Assert.Contains("archidekt: alice, moxfield: alice2", measured.Children[4].TextContent);
            Assert.Contains("measured 2026-12-10", measured.Children[4].TextContent);
        });
    }

    private static CreatorProfileSource Source(string slug) => new()
    {
        Slug = slug,
        Platform = "moxfield",
        ProfileUsername = "saved-user",
        UpdatedUtc = Timestamp,
    };
}
