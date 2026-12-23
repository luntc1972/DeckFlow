using Bunit;
using AngleSharp.Html.Parser;
using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.MeasuredStyleExtraction;
using DeckFlow.Core.Models;
using DeckFlow.Studio.Models;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.Services.CreatorStyle;
using DeckFlow.Studio.Tests.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Studio.Tests;

public sealed class CreatorProfilePageTests : BunitContext
{
    private readonly ProfileLinkTestServices _fixtures = new();
    private readonly FakeCreatorSuppressionStore _suppressionStore = new();

    public CreatorProfilePageTests()
    {
        _fixtures.Register(Services, _suppressionStore);
    }

    [Fact]
    public void CreatorProfileForm_ValidationErrors_RendersEachMessage()
    {
        var model = new CreatorProfileViewModel
        {
            ValidationErrors = new Dictionary<string, IReadOnlyList<string>>
            {
                ["name"] = ["Name required.", "Name too short."],
                ["platform"] = ["Platform required."],
            },
        };
        var cut = Render<CreatorProfileForm>(p => p.Add(x => x.Model, model));
        Assert.Equal(["Name required.", "Name too short.", "Platform required."],
            cut.FindAll(".alert-danger").Select(element => element.TextContent.Trim()));
    }

    [Fact]
    public void Index_EmptyModel_RendersFormControls()
    {
        var vm = new CreatorProfileViewModel();

        var html = RenderModel(vm);

        Assert.Contains("id=\"creator-profile-slug\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"creator-profile-username\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"creator-profile-platform\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"creator-profile-force-refresh\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Index_EmptyModel_ArchidektOptionIsSelected()
    {
        var form = Render<CreatorProfileForm>(p => p.Add(x => x.Model, new CreatorProfileViewModel()));
        var select = Assert.IsAssignableFrom<AngleSharp.Html.Dom.IHtmlSelectElement>(form.Find("#creator-profile-platform"));
        Assert.Equal("archidekt", select.Value);
    }

    [Fact]
    public void Index_NoProfileAndNoReport_RendersNeitherProfileNorReportRegions()
    {
        var vm = new CreatorProfileViewModel();

        var html = RenderModel(vm);

        Assert.DoesNotContain("id=\"creator-profile-summary\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"creator-profile-metrics\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"creator-profile-decks\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"creator-profile-repeat-cards\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"creator-profile-repeat-commanders\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"creator-profile-category-tendencies\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Index_PopulatedProfileAndReport_RendersMetricsAndAllFourReportCollections()
    {
        var profile = new CreatorStyleProfile
        {
            Slug = "sample-creator",
            Platform = "archidekt",
            MinDecks = 7,
            InsufficientSample = false,
            MeasuredMetrics =
            [
                new MeasuredMetric { Metric = "category_ratio:ramp", Value = 12.3456, NumDecks = 7 },
            ],
            UpdatedUtc = new DateTimeOffset(2026, 9, 9, 12, 0, 0, TimeSpan.Zero),
        };
        var report = new DeckTendenciesReport
        {
            DeckCount = 2,
            Decks =
            [
                new DeckTendencyDeckRow
                {
                    DeckId = "deck-1",
                    CardCount = 100,
                    FolderName = "Brew Box",
                    Commanders = ["Atraxa, Praetors' Voice"],
                },
            ],
            RepeatCards =
            [
                new RepeatCardRow { CardName = "Sol Ring", DeckCount = 2, Frequency = 1.0, IsPersonalStaple = true },
            ],
            RepeatCommanders =
            [
                new RepeatCardRow { CardName = "Atraxa, Praetors' Voice", DeckCount = 2, Frequency = 1.0, IsPersonalStaple = false },
            ],
            CategoryTendencies =
            [
                new CategoryTendencyRow { Category = "Ramp", AverageCountPerDeck = 2.5, PresenceRatio = 1.0 },
            ],
        };
        var vm = new CreatorProfileViewModel
        {
            Profile = profile,
            Report = report,
            DeckCuration = [new CreatorDeckCurationRow { DeckId = "deck-1", DeckName = "Sample Deck" }]
        };

        var html = RenderModel(vm);

        Assert.Contains("category_ratio:ramp", html, StringComparison.Ordinal);
        Assert.Contains("Sample Deck", html, StringComparison.Ordinal);
        Assert.Contains("Sol Ring", html, StringComparison.Ordinal);
        Assert.Contains("Atraxa, Praetors", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Ramp", html, StringComparison.Ordinal);
        Assert.Contains("id=\"creator-profile-decks\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"creator-profile-repeat-cards\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"creator-profile-repeat-commanders\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"creator-profile-category-tendencies\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Index_UntrustedUpstreamStringsContainingMarkup_AreHtmlEncoded()
    {
        const string malicious = "<script>alert('x')</script>";
        var profile = new CreatorStyleProfile
        {
            Slug = "sample-creator",
            Platform = "archidekt",
            MinDecks = 7,
            UpdatedUtc = new DateTimeOffset(2026, 9, 9, 12, 0, 0, TimeSpan.Zero),
        };
        var report = new DeckTendenciesReport
        {
            DeckCount = 1,
            Decks =
            [
                new DeckTendencyDeckRow
                {
                    DeckId = "deck-1",
                    CardCount = 100,
                    FolderName = malicious,
                    Commanders = [malicious],
                },
            ],
            RepeatCards =
            [
                new RepeatCardRow { CardName = malicious, DeckCount = 2, Frequency = 1.0, IsPersonalStaple = false },
            ],
            RepeatCommanders = [],
            CategoryTendencies =
            [
                new CategoryTendencyRow { Category = malicious, AverageCountPerDeck = 1.0, PresenceRatio = 1.0 },
            ],
        };
        var vm = new CreatorProfileViewModel
        {
            Profile = profile,
            Report = report,
            DeckCuration = [new CreatorDeckCurationRow { DeckId = "deck-1", DeckName = malicious }]
        };

        var html = RenderModel(vm);

        Assert.DoesNotContain("<script>alert('x')</script>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", html, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(malicious, new HtmlParser().ParseDocument(html).QuerySelector("[data-label=Deck] span")!.TextContent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Index_EmptyModel_UsesSharedFormCardFieldsAndPrimaryRun(bool withCreators)
    {
        var cut = Render<CreatorProfileForm>(p => p
            .Add(x => x.Model, new CreatorProfileViewModel())
            .Add(x => x.Creators, withCreators ? new[] { new CreatorPickerOption("Sample", "sample") } : null));
        var document = new HtmlParser().ParseDocument(cut.Markup);
        var form = Assert.Single(document.QuerySelectorAll("form.card[aria-label='Creator profile run form']"));
        Assert.Equal(4, form.QuerySelectorAll(".mb-3").Length);
        var ids = new[] { "creator-profile-slug", "creator-profile-username", "creator-profile-platform", "creator-profile-force-refresh" };
        Assert.Equal(ids, form.QuerySelectorAll(".mb-3").Select(field => field.QuerySelector("label")?.GetAttribute("for")).ToArray());
        Assert.Equal(ids, form.QuerySelectorAll(".mb-3").Select(field => field.QuerySelector("[id]")?.Id).ToArray());
        if (withCreators)
        {
            var slugField = form.QuerySelectorAll(".mb-3")[0];
            var fieldIds = slugField.QuerySelectorAll("[id]").Select(field => field.Id).ToArray();
            Assert.Equal(new[] { "creator-profile-slug", "creator-profile-saved-creator" }, fieldIds);
        }
        Assert.Null(form.QuerySelector("table"));
        var button = Assert.Single(form.QuerySelectorAll("button[type='submit'].btn.btn-primary"));
        Assert.Equal("Run Crawl + Measure", button.TextContent.Trim());

        var stack = Assert.Single(document.QuerySelectorAll("body > div"));
        Assert.Same(form, Assert.Single(stack.Children));
    }

    [Fact]
    public void Index_ErrorAndInsufficientSample_UseDangerAndWarningBanners()
    {
        var profile = new CreatorStyleProfile { Slug = "sample-creator", Platform = "archidekt", MinDecks = 7, InsufficientSample = true, UpdatedUtc = DateTimeOffset.UtcNow };
        var document = new HtmlParser().ParseDocument(RenderModel(new CreatorProfileViewModel { ErrorMessage = "crawl failed <b>x</b>", Profile = profile }));
        Assert.Equal("crawl failed <b>x</b>", Assert.Single(document.QuerySelectorAll("div.alert.alert-danger[role=alert]")).TextContent.Trim());
        Assert.Contains("below the minimum deck floor", Assert.Single(document.QuerySelectorAll("div.alert.alert-warning[role=status]")).TextContent, StringComparison.Ordinal);
        Assert.Empty(document.QuerySelectorAll("b"));
        var children = Assert.Single(document.QuerySelectorAll("body > div")).Children;
        Assert.Contains("danger", children[0].ClassName);
        Assert.Contains("warning", children[1].ClassName);
        Assert.Equal("FORM", children[2].TagName);
    }

    [Fact]
    public void Index_PopulatedReport_SectionsAreSharedCards()
    {
        var document = new HtmlParser().ParseDocument(RenderModel(CreateReportModel()));
        var expected = new[] { "creator-profile-summary", "creator-profile-metrics", "creator-profile-decks", "creator-profile-repeat-cards", "creator-profile-repeat-commanders", "creator-profile-category-tendencies" };
        var cards = document.QuerySelectorAll("section.card[aria-labelledby]");
        Assert.Equal(expected, cards.Select(card => card.GetAttribute("aria-labelledby")).ToArray());
        foreach (var card in cards)
        {
            var id = card.GetAttribute("aria-labelledby");
            Assert.NotNull(card.QuerySelector($"h2#{id}"));
            Assert.NotNull(card.QuerySelector("table.table.table-striped caption"));
        }
        Assert.Empty(document.QuerySelectorAll(".admin-tools__section"));
        Assert.Equal(expected, Assert.Single(document.QuerySelectorAll("body > div")).QuerySelectorAll("section").Select(card => card.GetAttribute("aria-labelledby")).ToArray());
    }

    [Fact]
    public void Index_EmptyReportCollections_KeepEmptyRowsInsideCards()
    {
        var model = CreateReportModel(emptyCollections: true);
        var document = new HtmlParser().ParseDocument(RenderModel(model));
        foreach (var (id, colspan, text) in new[] { ("creator-profile-decks", 8, "No decks."), ("creator-profile-repeat-cards", 4, "No repeat cards."), ("creator-profile-repeat-commanders", 4, "No repeat commanders."), ("creator-profile-category-tendencies", 5, "No category tendencies.") })
        {
            var card = Assert.Single(document.QuerySelectorAll($"body > div > section.card[aria-labelledby='{id}']"));
            var row = Assert.Single(card.QuerySelectorAll("table.table.table-striped tbody tr"));
            var cell = Assert.Single(row.QuerySelectorAll("td"));
            Assert.Equal(colspan.ToString(), cell.GetAttribute("colspan"));
            Assert.Equal(text, cell.TextContent.Trim());
        }
    }

    [Fact]
    public void Index_EmptyReportTables_RenderEmptyCells()
    {
        var document = new HtmlParser().ParseDocument(RenderModel(CreateReportModel(emptyCollections: true)));
        var cells = document.QuerySelectorAll("section.card table.table.table-striped td[colspan]");

        Assert.Equal(4, cells.Length);
        Assert.Equal(["No decks.", "No repeat cards.", "No repeat commanders.", "No category tendencies."], cells.Select(cell => cell.TextContent.Trim()).ToArray());
        Assert.Equal(["8", "4", "4", "5"], cells.Select(cell => cell.GetAttribute("colspan")!).ToArray());
    }

    private static CreatorProfileViewModel CreateReportModel(bool emptyCollections = false) => new()
    {
        Slug = "sample-creator",
        DeckCuration = emptyCollections ? [] : [new CreatorDeckCurationRow { DeckId = "deck", DeckName = "Deck" }],
        Profile = new CreatorStyleProfile { Slug = "sample-creator", Platform = "archidekt", MinDecks = 7, UpdatedUtc = DateTimeOffset.UtcNow, MeasuredMetrics = [new MeasuredMetric { Metric = "ramp", Value = 1, NumDecks = 2 }] },
        Report = new DeckTendenciesReport
        {
            DeckCount = 2,
            Decks = emptyCollections ? [] : [new DeckTendencyDeckRow { DeckId = "deck", DeckName = "Deck", CardCount = 100, FolderName = "Folder", Commanders = ["Commander"] }],
            RepeatCards = emptyCollections ? [] : [new RepeatCardRow { CardName = "Card", DeckCount = 2, Frequency = 1, IsPersonalStaple = true }],
            RepeatCommanders = emptyCollections ? [] : [new RepeatCardRow { CardName = "Commander", DeckCount = 2, Frequency = 1, IsPersonalStaple = false }],
            CategoryTendencies = emptyCollections ? [] : [new CategoryTendencyRow { Category = "Ramp", AverageCountPerDeck = 1, PresenceRatio = 1 }],
        },
    };

    [Fact]
    public void CreatorProfilePage_Run_RendersMeasuredResult()
    {
        Services.AddSingleton(CreatorProfileCoordinatorTests.Build());
        Services.AddLogging();
        var page = Render<CreatorProfile>();
        page.Find("#creator-profile-slug").Change("sample");
        page.Find("#creator-profile-username").Change("user");
        page.Find("form").Submit();
        page.WaitForAssertion(() => Assert.Single(page.FindAll("#creator-profile-summary")));
        Assert.Single(page.FindAll("#creator-profile-decks"));
    }

    /// <summary>Verifies that removing the primary account refreshes the rendered measurement and primary identity.</summary>
    [Fact]
    public async Task CreatorProfilePage_RemoveAccount_RendersRemeasuredProfileAndReport()
    {
        var measurement = CreatorProfileCoordinatorTests.NewBuildResult("sample", "moxfield");
        measurement = measurement with
        {
            Profile = measurement.Profile with
            {
                MeasuredMetrics = [measurement.Profile.MeasuredMetrics[0] with { Value = 3.5, NumDecks = 1 }],
            },
            Samples = [measurement.Samples[1]],
        };
        var page = await RenderWithTwoMeasuredAccountsAsync((_, _, _) => Task.FromResult(measurement));

        page.Find("#creator-profile-accounts button.btn-outline-danger").Click();

        page.WaitForAssertion(() =>
        {
            Assert.Equal("3.5", page.Find("[aria-labelledby=creator-profile-metrics] [data-label=Value]").TextContent);
            var deck = Assert.Single(page.FindAll("[aria-labelledby=creator-profile-decks] [data-label='Deck'] code"));
            Assert.Equal("deck-2", deck.TextContent);
            Assert.Equal("other", page.Find("#creator-profile-username").GetAttribute("value"));
            Assert.Equal("moxfield", page.Find("#creator-profile-platform").GetAttribute("value"));
            Assert.Equal("sample", page.Find("#creator-profile-slug").GetAttribute("value"));
            Assert.Equal("Sample Builder", page.Find("#creator-profile-display-name").GetAttribute("value"));
        });
    }

    /// <summary>Verifies that only a removal returning a measurement clears the pending curation notice.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CreatorProfilePage_RemoveAccount_RefreshesPendingDeckNoticeOnlyWithProfile(bool returnsProfile)
    {
        const string notice = "Deck changes are saved. Run Crawl + Measure to update the measured profile.";
        var suppressionStore = new FakeCreatorSuppressionStore();
        var page = await RenderWithTwoMeasuredAccountsAsync(
            (slug, platform, _) => Task.FromResult(CreatorProfileCoordinatorTests.NewBuildResult(slug, platform)),
            suppressionStore);

        page.Find("[data-label=Include] input").Change(false);
        page.WaitForAssertion(() => Assert.Equal(notice, page.Find("p[role=status]").TextContent));

        // Why: A suppressed removal returns without a profile and leaves the saved deck change pending.
        if (!returnsProfile)
        {
            suppressionStore.Suppressed.Add("sample");
        }

        page.Find("#creator-profile-accounts button.btn-outline-danger").Click();

        page.WaitForAssertion(() =>
        {
            if (returnsProfile)
            {
                Assert.Single(page.FindAll("#creator-profile-accounts .list-group-item"));
                Assert.Empty(page.FindAll("p[role=status]"));
            }
            else
            {
                Assert.Equal("This creator is suppressed and cannot be rebuilt.",
                    page.Find("#creator-profile-accounts [role=alert]").TextContent);
                Assert.Equal(notice, page.Find("p[role=status]").TextContent);
            }
        });
    }

    /// <summary>Verifies that a failed re-measurement clears the previous results and explains how to refresh them.</summary>
    [Fact]
    public async Task CreatorProfilePage_RemoveAccountMeasurementFails_ClearsProfileAndShowsError()
    {
        var page = await RenderWithTwoMeasuredAccountsAsync(
            (_, _, _) => throw new InvalidOperationException("Cache measurement failed."));

        page.Find("#creator-profile-accounts button.btn-outline-danger").Click();

        page.WaitForAssertion(() =>
        {
            Assert.Equal(
                "The account was removed, but the profile could not be re-measured. Run the builder again to refresh it.",
                page.Find("#creator-profile-accounts [role=alert]").TextContent.Trim());
            Assert.Empty(page.FindAll("#creator-profile-summary, #creator-profile-metrics, #creator-profile-repeat-cards"));
            Assert.Equal("deck-2", Assert.Single(page.FindAll("[aria-labelledby=creator-profile-decks] [data-label='Deck'] code")).TextContent);
            Assert.Equal("other", page.Find("#creator-profile-username").GetAttribute("value"));
        });
    }

    [Fact]
    public void CreatorProfilePage_SuppressionReadCanceled_LogsWarningNotError()
    {
        var logger = new CreatorProfileCoordinatorTests.LevelLogger<DeckFlow.Studio.ViewModels.CreatorProfileCoordinator>();
        Services.AddLogging();
        Services.AddSingleton(CreatorProfileCoordinatorTests.Build(suppressionStore: new FakeCreatorSuppressionStore
        {
            ReadException = new OperationCanceledException(),
        }, logger: logger));
        var page = Render<CreatorProfile>();
        page.Find("#creator-profile-slug").Change("sample");
        page.Find("#creator-profile-username").Change("user");
        page.Find("form").Submit();
        page.WaitForAssertion(() => Assert.Contains("Creator suppression check was canceled.", page.Find(".alert-danger").TextContent));
        Assert.Contains(LogLevel.Warning, logger.Levels);
        Assert.DoesNotContain(LogLevel.Error, logger.Levels);
    }

    /// <summary>Verifies that account rows identify the primary, crawl times, and remove actions.</summary>
    [Fact]
    public void CreatorProfileForm_WithAccounts_RendersListAndRemoveButtons()
    {
        CreatorProfileAccount[] accounts =
        [
            new()
            {
                Slug = "sample",
                Platform = "archidekt",
                Username = "alice",
                AddedUtc = DateTimeOffset.UnixEpoch,
                IsPrimary = true,
                LastCrawledUtc = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero),
            },
            new()
            {
                Slug = "sample",
                Platform = "moxfield",
                Username = "alice2",
                AddedUtc = DateTimeOffset.UnixEpoch,
            },
        ];
        var form = Render<CreatorProfileForm>(p => p
            .Add(x => x.Model, new CreatorProfileViewModel { Slug = "sample" })
            .Add(x => x.Accounts, accounts));

        Assert.Collection(form.FindAll("#creator-profile-accounts li"),
            primary =>
            {
                Assert.Contains("archidekt: alice", primary.TextContent);
                Assert.Contains("Primary", primary.TextContent);
                Assert.Contains("2026-12-10", primary.TextContent);
                Assert.NotNull(primary.QuerySelector("button"));
            },
            secondary =>
            {
                Assert.Contains("moxfield: alice2", secondary.TextContent);
                Assert.DoesNotContain("Primary", secondary.TextContent);
                Assert.Contains("Never crawled", secondary.TextContent);
                Assert.NotNull(secondary.QuerySelector("button"));
            });
    }

    /// <summary>Verifies that the last account has no remove action.</summary>
    [Fact]
    public void CreatorProfileForm_SingleAccount_HidesRemove()
    {
        var account = new CreatorProfileAccount
        {
            Slug = "sample",
            Platform = "archidekt",
            Username = "alice",
            AddedUtc = DateTimeOffset.UnixEpoch,
            IsPrimary = true,
        };
        var form = Render<CreatorProfileForm>(p => p
            .Add(x => x.Model, new CreatorProfileViewModel { Slug = "sample" })
            .Add(x => x.Accounts, new[] { account }));

        var row = Assert.Single(form.FindAll("#creator-profile-accounts li"));
        Assert.Contains("archidekt: alice", row.TextContent);
        Assert.Null(row.QuerySelector("button"));
    }

    /// <summary>Verifies that the add action forwards the entered platform and username.</summary>
    [Fact]
    public void CreatorProfileForm_AddClicked_RaisesOnAddAccount()
    {
        var additions = new List<(string Platform, string Username)>();
        var onAdd = EventCallback.Factory.Create<(string Platform, string Username)>(this, additions.Add);
        var form = Render<CreatorProfileForm>(p => p
            .Add(x => x.Model, new CreatorProfileViewModel())
            .Add(x => x.OnAddAccount, onAdd));

        form.Find("#creator-profile-add-platform").Change("moxfield");
        form.Find("#creator-profile-add-username").Change("alice2");
        form.Find("#creator-profile-add-account").Click();

        Assert.Equal(("moxfield", "alice2"), Assert.Single(additions));
    }

    /// <summary>Verifies that the display name renders from and writes back to the model.</summary>
    [Fact]
    public void CreatorProfileForm_DisplayName_Binds()
    {
        var model = new CreatorProfileViewModel { DisplayName = "Alice" };
        var form = Render<CreatorProfileForm>(p => p.Add(x => x.Model, model));

        Assert.Equal("Alice", form.Find("#creator-profile-display-name").GetAttribute("value"));
        form.Find("#creator-profile-display-name").Change("Alice Builds");

        Assert.Equal("Alice Builds", model.DisplayName);
    }

    /// <summary>Displays exclusion reasons, source and metrics for the curation rows.</summary>
    [Fact]
    public void CreatorProfileForm_RendersCurationRowsWithReasons()
    {
        var model = new CreatorProfileViewModel
        {
            DeckCuration =
            [
                new CreatorDeckCurationRow
                {
                    DeckId = "duplicate", Platform = "archidekt", CardCount = 100, HasAutomaticExclusion = true,
                    Reason = "Near-duplicate of another of this builder's decks (excluded by default)"
                },
                new CreatorDeckCurationRow
                {
                    DeckId = "excluded", DeckName = "Excluded deck", IncludedOverride = false, Reason = "Excluded by owner"
                },
                new CreatorDeckCurationRow
                {
                    DeckId = "oversized", CardCount = 700, IsSkipped = true, Reason = "Oversized (700 cards) — never measured"
                },
                new CreatorDeckCurationRow
                {
                    DeckId = "manual", IsManual = true, IsCounted = true, Health = 0.75, Combos = 2
                }
            ]
        };
        var form = Render<CreatorProfileForm>(p => p.Add(x => x.Model, model));

        Assert.Equal(new[]
        {
            "Near-duplicate of another of this builder's decks (excluded by default)",
            "Excluded by owner", "Oversized (700 cards) — never measured", ""
        }, form.FindAll("[data-label=Reason]").Select(cell => cell.TextContent.Trim()));
        Assert.Equal(new[] { "crawled", "crawled", "crawled", "manual" },
            form.FindAll("[data-label=Source]").Select(cell => cell.TextContent.Trim()));
        Assert.Equal(new[] { "", "", "", "0.75" }, form.FindAll("[data-label=Health]").Select(cell => cell.TextContent));
        Assert.Equal(new[] { "", "", "", "2" }, form.FindAll("[data-label=Combos]").Select(cell => cell.TextContent));
        Assert.Equal("Reset", Assert.Single(form.FindAll("[data-label=Include] button")).TextContent);
    }

    /// <summary>Disables inclusion for oversized decks.</summary>
    [Fact]
    public void CreatorProfileForm_SkippedRow_CheckboxDisabled()
    {
        var model = new CreatorProfileViewModel
        {
            DeckCuration = [new CreatorDeckCurationRow { DeckId = "oversized", IsSkipped = true }]
        };
        var form = Render<CreatorProfileForm>(p => p.Add(x => x.Model, model));

        Assert.True(form.Find("[data-label=Include] input").HasAttribute("disabled"));
    }

    /// <summary>Passes an explicit false override when the owner unchecks a counted deck.</summary>
    [Fact]
    public void CreatorProfileForm_UntickRaisesSetIncludedFalse()
    {
        var model = new CreatorProfileViewModel
        {
            DeckCuration = [new CreatorDeckCurationRow { DeckId = "deck-1", IsCounted = true }]
        };
        (string DeckId, bool? Included)? change = null;
        var form = Render<CreatorProfileForm>(p => p.Add(x => x.Model, model)
            .Add(x => x.OnSetDeckIncluded, ((string DeckId, bool? Included) choice) => { change = choice; }));

        form.Find("[data-label=Include] input").Change(false);

        Assert.Equal<(string DeckId, bool? Included)?>(("deck-1", false), change);
    }

    /// <summary>Passes the manual deck identifier when the owner clicks Remove.</summary>
    [Fact]
    public void CreatorProfileForm_ManualRow_RemoveRaisesEvent()
    {
        var model = new CreatorProfileViewModel
        {
            DeckCuration = [new CreatorDeckCurationRow { DeckId = "manual", IsManual = true }]
        };
        string? removed = null;
        var form = Render<CreatorProfileForm>(p => p.Add(x => x.Model, model)
            .Add(x => x.OnRemoveManualDeck, (string deckId) => { removed = deckId; }));

        form.Find("[data-label=Deck] button").Click();

        Assert.Equal("manual", removed);
    }

    /// <summary>Submits the deck URL separately from the profile run form.</summary>
    [Fact]
    public void CreatorProfileForm_AddByUrl_RaisesEvent()
    {
        const string deckUrl = "https://archidekt.com/decks/42/example";
        var model = new CreatorProfileViewModel { Slug = "sample" };
        string? added = null;
        var form = Render<CreatorProfileForm>(p => p.Add(x => x.Model, model)
            .Add(x => x.CurationSlug, model.Slug).Add(x => x.OnAddManualDeck, (string url) => { added = url; }));

        form.Find("#creator-profile-deck-url").Change(deckUrl);
        form.Find("[aria-labelledby=creator-profile-decks] form").Submit();

        Assert.Equal(deckUrl, added);
    }

    /// <summary>Shows saved curation immediately and replaces the measurement on the next run.</summary>
    [Fact]
    public async Task CreatorProfilePage_ExcludeDeck_KeepsMetricsAndShowsPendingUntilRun()
    {
        var page = await RenderWithTwoMeasuredAccountsAsync(
            (_, _, _) => throw new InvalidOperationException("Unexpected cache-only measurement."),
            buildDetailedAsync: async (slug, platform, cancellationToken) =>
            {
                var result = CreatorProfileCoordinatorTests.NewBuildResult(slug, platform);
                var selections = await _fixtures.DeckDatabase.Cache.GetSelectionsAsync(slug, cancellationToken);
                if (selections.Count == 0)
                {
                    return result;
                }

                var selection = Assert.Single(selections);
                Assert.Equal("deck-1", selection.DeckId);
                Assert.Equal(false, selection.IncludedOverride);
                return result with { Profile = result.Profile with { MinDecks = 1 }, Samples = [result.Samples[1]] };
            });

        const string minDecksCell = "[aria-labelledby=creator-profile-summary] tr:nth-child(3) td";
        const string metricsCell = "[aria-labelledby=creator-profile-metrics] [data-label=Value]";
        const string repeatCards = "[aria-labelledby=creator-profile-repeat-cards]";
        const string pendingNotice = "p[role=status]";
        string previousRepeatCards = page.Find(repeatCards).TextContent;

        page.Find("[data-label=Include] input").Change(false);

        page.WaitForAssertion(() =>
        {
            Assert.False(page.Find("[data-label=Include] input").HasAttribute("checked"));
            Assert.Equal("Excluded by owner", page.Find("[data-label=Reason]").TextContent);
            Assert.Equal("7", page.Find(minDecksCell).TextContent);
            Assert.Equal("12.346", page.Find(metricsCell).TextContent);
            Assert.Equal(previousRepeatCards, page.Find(repeatCards).TextContent);
            Assert.Equal("Deck changes are saved. Run Crawl + Measure to update the measured profile.",
                page.Find(pendingNotice).TextContent);
        });

        page.Find("form").Submit();

        page.WaitForAssertion(() =>
        {
            Assert.Equal("1", page.Find(minDecksCell).TextContent);
            Assert.Empty(page.FindAll(pendingNotice));
        });
    }

    /// <summary>Shows the actual main-deck count in the automatic exclusion reason.</summary>
    [Fact]
    public async Task CreatorProfilePage_UndersizedDeck_ShowsAutomaticExclusionReason()
    {
        var page = await RenderWithTwoMeasuredAccountsAsync(
            (_, _, _) => throw new InvalidOperationException("Unexpected cache-only measurement."));
        var cache = _fixtures.DeckDatabase.Cache;
        var undersized = CreateCachedDeck("deck-1", "archidekt") with
        {
            Entries =
            [
                new DeckEntry { Name = "Plains", NormalizedName = "plains", Quantity = 89, Board = "mainboard" },
                new DeckEntry { Name = "Island", NormalizedName = "island", Quantity = 11, Board = "sideboard" },
            ],
        };
        Assert.True(await cache.UpsertForAccountAsync(undersized, "user"));
        await cache.ReplaceAutoExclusionsAsync("sample", [("archidekt", "deck-1", "undersized")]);

        page.Find("form").Submit();

        page.WaitForAssertion(() =>
        {
            Assert.Equal("89", page.Find("[data-label=Cards]").TextContent);
            Assert.Equal("Undersized (89 cards) — excluded by default",
                page.Find("[data-label=Reason]").TextContent);
            Assert.False(page.Find("[data-label=Include] input").HasAttribute("checked"));
        });
    }

    /// <summary>Selecting another builder clears the pending deck change notice.</summary>
    [Fact]
    public async Task CreatorProfilePage_PickDifferentBuilder_ClearsPendingNotice()
    {
        _fixtures.Creators.Seed(("Alpha", "https://youtube.com/@Alpha"));
        _fixtures.Resolver.Identities["Alpha"] = new CreatorIdentity("alpha", [], [], []);
        var page = await RenderWithTwoMeasuredAccountsAsync(
            (_, _, _) => throw new InvalidOperationException("Unexpected cache-only measurement."));

        page.Find("[data-label=Include] input").Change(false);
        page.WaitForAssertion(() => Assert.Single(page.FindAll("p[role=status]")));

        page.Find("#creator-profile-saved-creator").Change("alpha");

        page.WaitForAssertion(() =>
        {
            Assert.Equal("alpha", page.Find("#creator-profile-slug").GetAttribute("value"));
            Assert.Empty(page.FindAll("p[role=status]"));
        });
    }

    /// <summary>Verifies that a failed account change logs a sanitized query slug.</summary>
    [Fact]
    public async Task AddAccountAsync_SuppressionLookupFailsWithControlCharactersInQuerySlug_LogsSanitizedSlug()
    {
        const string slug = "sam\r\n\u001Bple";
        var logger = new FakeLogger<CreatorProfile>();
        Services.AddSingleton<ILogger<CreatorProfile>>(logger);
        Services.AddSingleton(CreatorProfileCoordinatorTests.Build(suppressionStore: new FakeCreatorSuppressionStore
        {
            ReadException = new InvalidOperationException("unavailable")
        }));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/creator-profile?slug={Uri.EscapeDataString(slug)}");
        var page = Render<CreatorProfile>();
        var form = page.FindComponent<CreatorProfileForm>();

        await form.InvokeAsync(() => form.Instance.OnAddAccount.InvokeAsync(("archidekt", "user")));

        var warning = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Equal("Could not complete a creator profile account change for sample", warning.Message);
    }

    /// <summary>Checks that curation reload logs a sanitized query slug when the store fails.</summary>
    [Fact]
    public void ReloadDecksAsync_StoreFailsWithControlCharactersInQuerySlug_LogsSanitizedSlug()
    {
        const string slug = "sam\r\n\u001Bple";
        _suppressionStore.ReadException = new InvalidOperationException("unavailable");
        var suppressionGate = new FakeCreatorSuppressionGate(_suppressionStore);
        Services.AddSingleton(new DeckFlow.Studio.ViewModels.CreatorManagementCoordinator(
            _fixtures.Creators, _suppressionStore, TimeProvider.System, _fixtures.Resolver, suppressionGate));
        var logger = new FakeLogger<CreatorProfile>();
        Services.AddSingleton<ILogger<CreatorProfile>>(logger);
        Services.AddSingleton(CreatorProfileCoordinatorTests.Build());
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/creator-profile?slug={Uri.EscapeDataString(slug)}");

        Render<CreatorProfile>();

        Assert.Equal(slug, Assert.Single(_fixtures.Sources.Reads));
        Assert.Equal(slug, Assert.Single(suppressionGate.Reads));
        var warning = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Equal("Could not load creator deck curation for sample", warning.Message);
    }

    /// <summary>A refused deck change shows its error without marking the measurement pending.</summary>
    [Fact]
    public async Task CreatorProfilePage_DeckChangeRejected_ShowsErrorWithoutPendingNotice()
    {
        var suppressionStore = new FakeCreatorSuppressionStore();
        var page = await RenderWithTwoMeasuredAccountsAsync(
            (_, _, _) => throw new InvalidOperationException("Unexpected cache-only measurement."), suppressionStore);
        suppressionStore.Suppressed.Add("sample");

        page.Find("[data-label=Include] input").Change(false);

        page.WaitForAssertion(() =>
        {
            Assert.Equal("This creator is suppressed and cannot be rebuilt.",
                page.Find("[aria-labelledby=creator-profile-decks] [role=alert]").TextContent);
            Assert.Empty(page.FindAll("p[role=status]"));
        });
    }

    /// <summary>Reloads curation from the store when a deck change throws.</summary>
    [Fact]
    public async Task CreatorProfilePage_DeckChangeFails_ShowsErrorAndReloadsRows()
    {
        var suppressionStore = new FakeCreatorSuppressionStore();
        var page = await RenderWithTwoMeasuredAccountsAsync(
            (_, _, _) => throw new InvalidOperationException("Unexpected measurement."), suppressionStore);

        Assert.DoesNotContain(page.FindAll("[data-label=Reason]"), reason => reason.TextContent == "Excluded by owner");
        Assert.True(await _fixtures.DeckDatabase.Cache.SetIncludedOverrideAsync("sample", "deck-1", false));
        suppressionStore.ReadException = new InvalidOperationException("Suppression check failed.");

        page.Find("[data-label=Include] input").Change(false);

        page.WaitForAssertion(() =>
        {
            Assert.Equal("Could not complete the deck change.",
                page.Find("[aria-labelledby=creator-profile-decks] [role=alert]").TextContent);
            Assert.Contains(page.FindAll("[data-label=Reason]"), reason => reason.TextContent == "Excluded by owner");
        });
    }

    private async Task<IRenderedComponent<CreatorProfile>> RenderWithTwoMeasuredAccountsAsync(
        Func<string, string, CancellationToken, Task<MeasuredStyleBuildResult>> measureFromCacheAsync,
        FakeCreatorSuppressionStore? suppressionStore = null,
        Func<string, string, CancellationToken, Task<MeasuredStyleBuildResult>>? buildDetailedAsync = null)
    {
        var database = _fixtures.DeckDatabase;
        await database.Sources.UpsertAsync(new CreatorProfileSource
        {
            Slug = "sample",
            Platform = "archidekt",
            ProfileUsername = "user",
            UpdatedUtc = DateTimeOffset.UnixEpoch,
        });
        await database.Sources.AddAccountAsync(new CreatorProfileAccount
        {
            Slug = "sample",
            Platform = "moxfield",
            Username = "other",
            AddedUtc = DateTimeOffset.UnixEpoch.AddDays(1),
        });
        Assert.True(await database.Cache.UpsertForAccountAsync(CreateCachedDeck("deck-1", "archidekt"), "user"));
        Assert.True(await database.Cache.UpsertForAccountAsync(CreateCachedDeck("deck-2", "moxfield"), "other"));
        Services.AddSingleton(new CreatorProfileLinkService(database.Sources, _fixtures.Profiles,
            NullLogger<CreatorProfileLinkService>.Instance));
        Services.AddSingleton(CreatorProfileCoordinatorTests.Build(
            store: database.Sources, buildDetailedAsync: buildDetailedAsync, measureFromCacheAsync: measureFromCacheAsync,
            curationStore: database.Cache,
            suppressionStore: suppressionStore));

        var page = Render<CreatorProfile>();
        page.Find("#creator-profile-slug").Change("sample");
        page.Find("#creator-profile-username").Change("user");
        page.Find("#creator-profile-display-name").Change("Sample Builder");
        page.Find("form").Submit();
        page.WaitForAssertion(() =>
        {
            Assert.Equal("12.346", page.Find("[aria-labelledby=creator-profile-metrics] [data-label=Value]").TextContent);
            Assert.Equal(2, page.FindAll("[aria-labelledby=creator-profile-decks] [data-label='Deck']").Count);
            Assert.Equal(2, page.FindAll("#creator-profile-accounts button.btn-outline-danger").Count);
        });
        return page;
    }

    private static CreatorDeckCacheEntry CreateCachedDeck(string deckId, string platform) => new()
    {
        CreatorSlug = "sample",
        DeckId = deckId,
        Platform = platform,
        ContentHash = deckId,
        Size = 100,
        ConfidenceMarker = "ok",
        Entries = [],
        CachedUtc = DateTimeOffset.UnixEpoch
    };

    private string RenderModel(CreatorProfileViewModel model) => Render<CreatorProfileForm>(p => p.Add(x => x.Model, model)
        .Add(x => x.CurationSlug, string.IsNullOrEmpty(model.Slug) ? null : model.Slug)).Markup;
}
