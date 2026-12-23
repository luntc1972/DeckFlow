using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Models;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Controllers.Admin;
using DeckFlow.Web.Models;
using DeckFlow.Web.Models.Admin;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Harvest;
using DeckFlow.Web.Tests.Services;
using DeckFlow.Web.Tests.TestDoubles;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.ObjectPool;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Tests for <see cref="AdminHarvestController"/> covering harvested-commander paging, same-origin guards, and render paths.
/// </summary>
[Collection("ArchidektThrottleSerial")]
public sealed class AdminHarvestControllerTests
{
    private const string OpenPanelKey = "AdminHarvestOpenPanel";

    [Fact]
    public async Task Commanders_ClampsHugePageToDeckTotalPages()
    {
        var store = NewStore(distinctProcessedCommanderCount: 3);
        var controller = Build(store, crossOrigin: false);

        var result = await controller.Commanders(page: 999999);

        var view = Assert.IsType<PartialViewResult>(result);
        var model = Assert.IsType<CommandersGridViewModel>(view.Model);
        Assert.Equal(model.DeckTotalPages, model.DeckPage);
        Assert.Equal(1, model.DeckPage);
    }

    [Fact]
    public async Task Commanders_ClampsZeroPageToOne()
    {
        var store = NewStore(distinctProcessedCommanderCount: 3);
        var controller = Build(store, crossOrigin: false);

        var result = await controller.Commanders(page: 0);

        var view = Assert.IsType<PartialViewResult>(result);
        var model = Assert.IsType<CommandersGridViewModel>(view.Model);
        Assert.Equal(1, model.DeckPage);
    }

    [Fact]
    public async Task Commanders_PassesClampedPageToPagedCommanderStore()
    {
        var store = NewStore(distinctProcessedCommanderCount: 125);
        var controller = Build(store, crossOrigin: false);

        var result = await controller.Commanders(page: 999999);

        var view = Assert.IsType<PartialViewResult>(result);
        var model = Assert.IsType<CommandersGridViewModel>(view.Model);
        Assert.Equal(model.DeckTotalPages, store.LastPagedCommanderPage);
        Assert.Equal(AdminHarvestViewModel.DefaultDeckPageSize, store.LastPagedCommanderPageSize);
        Assert.NotEqual(999999, store.LastPagedCommanderPage);
    }

    [Fact]
    public async Task Commanders_Search_PassesNormalizedSearchTermToStore()
    {
        var store = NewStore(distinctProcessedCommanderCount: 3);
        var controller = Build(store, crossOrigin: false);

        await controller.Commanders(page: 1, search: "tef");

        Assert.Equal("tef", store.LastCommanderGridQuery?.SearchTerm);
    }

    [Fact]
    public async Task Commanders_Search_BlankTermPassesNullToStore()
    {
        var store = NewStore(distinctProcessedCommanderCount: 3);
        var controller = Build(store, crossOrigin: false);

        await controller.Commanders(page: 1, search: "   ");

        Assert.Null(store.LastCommanderGridQuery?.SearchTerm);
    }

    [Fact]
    public async Task Commanders_Search_TruncatesTermBeforePassingToStore()
    {
        var store = NewStore(distinctProcessedCommanderCount: 3);
        var controller = Build(store, crossOrigin: false);

        await controller.Commanders(page: 1, search: new string('a', 101));

        Assert.Equal(100, store.LastCommanderGridQuery?.SearchTerm?.Length);
    }

    [Fact]
    public async Task Commanders_Search_ClampsPageUsingFilteredCount()
    {
        var store = NewStore(distinctProcessedCommanderCount: 500);
        store.FilteredCommanderCount = 3;
        var controller = Build(store, crossOrigin: false);

        var result = await controller.Commanders(page: 2, search: "tef");

        var view = Assert.IsType<PartialViewResult>(result);
        Assert.Equal(1, Assert.IsType<CommandersGridViewModel>(view.Model).DeckPage);
    }

    [Fact]
    public async Task Commanders_Search_PassesSortToStore()
    {
        var store = NewStore(distinctProcessedCommanderCount: 3);
        var controller = Build(store, crossOrigin: false);

        await controller.Commanders(page: 1, search: "tef", sortBy: "name", sortDir: "asc");

        Assert.Equal(CommanderSortColumn.Name, store.LastCommanderGridQuery?.SortBy);
        Assert.False(store.LastCommanderGridQuery?.Descending);
    }

    [Fact]
    public async Task Index_DoesNotQueryCommanderStoreDirectly()
    {
        var store = NewStore(distinctProcessedCommanderCount: 125);
        var controller = Build(store);

        var result = await controller.Index();

        var view = Assert.IsType<ViewResult>(result);
        Assert.IsType<AdminHarvestViewModel>(view.Model);
        Assert.Equal(0, store.LastPagedCommanderPage);
        Assert.Equal(0, store.GetDistinctProcessedCommanderCountCalls);
    }

    [Fact]
    public async Task Commanders_SameOrigin_ReturnsPartialView()
    {
        var store = NewStore(distinctProcessedCommanderCount: 125);
        var controller = Build(store, crossOrigin: false);

        var result = await controller.Commanders(page: 1);

        var partial = Assert.IsType<PartialViewResult>(result);
        Assert.Equal("_CommandersGrid", partial.ViewName);
        var model = Assert.IsType<CommandersGridViewModel>(partial.Model);
        Assert.Equal(1, model.DeckPage);
    }

    [Fact]
    public async Task Commanders_CrossOrigin_Returns403()
    {
        var store = NewStore(distinctProcessedCommanderCount: 125);
        var controller = Build(store, crossOrigin: true);

        var result = await controller.Commanders(page: 1);

        AssertForbidden(result);
    }

    [Fact]
    public async Task CommandersGrid_EmptyModel_RendersEmptyStateWithoutTable()
    {
        var model = new CommandersGridViewModel
        {
            DeckPage = 1,
            DeckPageSize = AdminHarvestViewModel.DefaultDeckPageSize,
            DeckTotalCount = 0,
        };

        var html = await RenderPartialViewAsync("_CommandersGrid", model);

        Assert.Contains("class=\"admin-empty\"", html, StringComparison.Ordinal);
        Assert.Contains("No harvested commanders yet.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<table class=\"admin-table\">", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandersGrid_EmptySearch_RendersSearchSpecificEncodedMessage()
    {
        var model = new CommandersGridViewModel
        {
            Query = CommanderGridQuery.FromRequest("A < B", null, null),
            DeckPage = 1,
            DeckPageSize = AdminHarvestViewModel.DefaultDeckPageSize,
            DeckTotalCount = 0,
        };

        var html = await RenderPartialViewAsync("_CommandersGrid", model);

        Assert.Contains("No commanders start with &quot;A &lt; B&quot;.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("No harvested commanders yet.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandersGrid_MultiPageModel_RendersNumberedPaginationWithCurrentPageStrong()
    {
        var model = new CommandersGridViewModel
        {
            HarvestedCommanders = new[]
            {
                new HarvestedCommanderRow("Commander One", 3, "2026-01-01T00:00:00.0000000Z"),
            },
            DeckPage = 2,
            DeckPageSize = AdminHarvestViewModel.DefaultDeckPageSize,
            DeckTotalCount = 250,
        };

        var html = await RenderPartialViewAsync("_CommandersGrid", model);

        Assert.Contains("data-page=\"1\"", html, StringComparison.Ordinal);
        Assert.Contains("data-page=\"3\"", html, StringComparison.Ordinal);
        Assert.Contains("<strong aria-current=\"page\">2</strong>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-page=\"2\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandersGrid_Disclosure_RendersOneFullWidthRowPerCommander()
    {
        var model = new CommandersGridViewModel { HarvestedCommanders = [new HarvestedCommanderRow("One", 1, "2026-01-01T00:00:00.0000000Z"), new HarvestedCommanderRow("Two", 2, "2026-01-02T00:00:00.0000000Z")] };

        var html = await RenderPartialViewAsync("_CommandersGrid", model);

        Assert.Equal(2, Regex.Matches(html, "data-commander-details").Count);
        Assert.Equal(2, Regex.Matches(html, "<tr class=\"admin-harvest__category-row\">").Count);
        Assert.Equal(2, Regex.Matches(html, "<td colspan=\"4\">").Count);
    }

    [Fact]
    public async Task CommandersGrid_Disclosure_HtmlEncodesCommanderNameAttribute()
    {
        var model = new CommandersGridViewModel { HarvestedCommanders = [new HarvestedCommanderRow("A \" < B", 1, "2026-01-01T00:00:00.0000000Z")] };

        var html = await RenderPartialViewAsync("_CommandersGrid", model);

        Assert.Contains("data-commander-details=\"A &quot; &lt; B\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HarvestRunLog_ErrorMessage_RendersErrorColumn()
    {
        var html = await RenderPartialViewAsync("_HarvestRunLog", new[] { CreateHarvestRun(errorMessage: "upstream failed") });

        Assert.Contains("upstream failed", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HarvestRunLog_Started_RendersMountainTimeWithUtcTitle()
    {
        var startedUtc = DateTimeOffset.Parse("2026-10-01T18:21:54Z");
        var html = await RenderPartialViewAsync("_HarvestRunLog", new[] { CreateHarvestRun(startedUtc: startedUtc) });

        Assert.Contains("title=\"2026-10-01 18:21:54Z\">2026-10-01 12:21:54 MDT", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HarvestRunLog_NotStarted_RendersRequestedTimeInMountainTime()
    {
        var html = await RenderPartialViewAsync("_HarvestRunLog", new[] { CreateHarvestRun() });

        Assert.Contains("title=\"2026-01-01 00:00:00Z\">2025-12-31 17:00:00 MST", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HarvestRunLog_Runs_RendersOneTableWithEightColumnHeadings()
    {
        var html = await RenderPartialViewAsync("_HarvestRunLog", new[] { CreateHarvestRun() });

        Assert.Equal(1, html.Split("<table", StringSplitOptions.None).Length - 1);
        Assert.Equal(8, html.Split("<th scope=\"col\">", StringSplitOptions.None).Length - 1);
        Assert.Equal(
            ["Started", "Kind", "Trigger", "State", "Decks", "Update counters", "Duration", "Error"],
            Regex.Matches(html, "<th scope=\"col\">([^<]+)</th>").Select(match => match.Groups[1].Value));
    }

    [Fact]
    public async Task HarvestRunLog_EmptyList_RendersNamedEmptyStateWithoutTable()
    {
        var html = await RenderPartialViewAsync("_HarvestRunLog", Array.Empty<HarvestRunRow>());

        Assert.Contains("id=\"harvest-run-log-heading\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"harvest-run-log-empty\"", html, StringComparison.Ordinal);
        Assert.Contains("class=\"admin-empty\"", html, StringComparison.Ordinal);
        Assert.Contains("No runs recorded yet.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<table", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HarvestIndex_StatsAvailability_RendersSameRunLogColumns(bool includesStats)
    {
        var runs = new[] { CreateHarvestRun() };
        var model = CreateHarvestViewModel(runs, includesStats);

        var html = await RenderPartialViewAsync("Index", model);

        Assert.Equal(8, html.Split("<th scope=\"col\">", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public async Task HarvestRunLog_ShortError_RendersPlainEncodedText()
    {
        var html = await RenderPartialViewAsync("_HarvestRunLog", new[] { CreateHarvestRun(errorMessage: "brief failure") });

        Assert.Contains("brief failure", html, StringComparison.Ordinal);
        Assert.DoesNotContain("admin-harvest__run-error", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HarvestRunLog_LongError_RendersDisclosureWithSummaryAndBody()
    {
        var error = new string('x', 81);
        var html = await RenderPartialViewAsync("_HarvestRunLog", new[] { CreateHarvestRun(errorMessage: error) });

        Assert.Contains("admin-harvest__run-error", html, StringComparison.Ordinal);
        Assert.Contains(new string('x', 80) + "&#x2026;", html, StringComparison.Ordinal);
        Assert.Contains(error, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HarvestRunLog_NullError_RendersEmDashWithoutDisclosure()
    {
        var html = await RenderPartialViewAsync("_HarvestRunLog", new[] { CreateHarvestRun() });

        Assert.Contains("&#x2014;", html, StringComparison.Ordinal);
        Assert.DoesNotContain("admin-harvest__run-error", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HarvestRunLog_HtmlError_EncodesSummaryAndBody()
    {
        var error = "<tag attr=\"quoted\">" + new string('x', 80);
        var html = await RenderPartialViewAsync("_HarvestRunLog", new[] { CreateHarvestRun(errorMessage: error) });

        Assert.Equal(2, html.Split("&lt;tag attr=&quot;quoted&quot;&gt;", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain(error, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HarvestIndex_ImportPanel_RendersProtectedSubmitUrlForm()
    {
        var html = await RenderPartialViewAsync("Index", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), includesStats: false));
        var importPanel = html[html.IndexOf("id=\"harvest-import-panel\"", StringComparison.Ordinal)..];

        Assert.Contains("<form method=\"post\"", importPanel, StringComparison.Ordinal);
        Assert.Contains("SubmitUrl", importPanel, StringComparison.Ordinal);
        Assert.Contains("name=\"__RequestVerificationToken\"", importPanel, StringComparison.Ordinal);
        Assert.Contains("id=\"url\" type=\"url\" name=\"url\"", importPanel, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunNow_InvalidDuration_SetsDangerBannerTone()
    {
        var jobService = new StubArchidektCacheJobService();
        var controller = Build(NewStore(0), jobService: jobService);
        await controller.RunNow("bulk", 1, CancellationToken.None);
        Assert.Equal("Invalid duration.", controller.TempData["AdminHarvestBanner"]);
        Assert.Equal("danger", controller.TempData["AdminHarvestBannerTone"]);
        Assert.Empty(jobService.Requests);
    }

    [Fact]
    public async Task RunNow_AllowedDuration_EnqueuesManualBulkRun()
    {
        var jobService = new StubArchidektCacheJobService();
        var controller = Build(NewStore(0), jobService: jobService);

        await controller.RunNow("bulk", 900, CancellationToken.None);

        Assert.Equal([(HarvestRunKind.Bulk, TimeSpan.FromSeconds(900), HarvestTriggerSource.Manual)], jobService.Requests);
        Assert.Equal("Run queued (cap 15 min).", controller.TempData["AdminHarvestBanner"]);
    }

    [Fact]
    public async Task RunNow_CrossOrigin_Returns403WithoutEnqueue()
    {
        var jobs = new StubArchidektCacheJobService();
        var result = await Build(NewStore(0), crossOrigin: true, jobService: jobs).RunNow("bulk", 60, CancellationToken.None);
        AssertForbidden(result); Assert.Empty(jobs.Requests);
    }

    [Fact]
    public async Task RunNow_UpdateOptionFromRenderedForm_EnqueuesManualUpdateRunEndToEnd()
    {
        var html = await RenderPartialViewAsync("Index", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), includesStats: false));
        var formStart = html.IndexOf("<form", StringComparison.Ordinal);
        var formEnd = html.IndexOf("</form>", formStart, StringComparison.Ordinal) + "</form>".Length;
        var form = html[formStart..formEnd];
        var updateOption = Regex.Match(form, "<option[^>]*value=\"([^\"]+)\"[^>]*>Update</option>");
        var jobService = new StubArchidektCacheJobService();
        var controller = Build(NewStore(0), jobService: jobService);

        Assert.True(updateOption.Success);
        Assert.Equal((int)ArchidektCacheJobService.UpdateRunDuration.TotalMinutes, AdminHarvestViewModel.UpdateRunCapMinutes);
        await controller.RunNow(updateOption.Groups[1].Value, 0, CancellationToken.None);

        Assert.Equal([(HarvestRunKind.Update, TimeSpan.Zero, HarvestTriggerSource.Manual)], jobService.Requests);
        Assert.Equal($"Update run queued (cap {AdminHarvestViewModel.UpdateRunCapMinutes} min).", controller.TempData["AdminHarvestBanner"]);
        Assert.Equal("success", controller.TempData["AdminHarvestBannerTone"]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(900)]
    [InlineData(3600)]
    [InlineData(7200)]
    [InlineData(-5)]
    public async Task RunNow_UpdateKind_IgnoresPostedDuration(int durationSeconds)
    {
        var jobService = new StubArchidektCacheJobService();
        await Build(NewStore(0), jobService: jobService).RunNow("update", durationSeconds, CancellationToken.None);
        Assert.Equal([(HarvestRunKind.Update, TimeSpan.Zero, HarvestTriggerSource.Manual)], jobService.Requests);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("url")]
    [InlineData("Bulk")]
    [InlineData("UPDATE")]
    [InlineData("1")]
    [InlineData(" bulk")]
    [InlineData("update ")]
    public async Task RunNow_InvalidKind_RejectsWithoutEnqueue(string? kind)
    {
        var jobService = new StubArchidektCacheJobService();
        var controller = Build(NewStore(0), jobService: jobService);
        await controller.RunNow(kind, 900, CancellationToken.None);
        Assert.Empty(jobService.Requests);
        Assert.Equal("Invalid run kind.", controller.TempData["AdminHarvestBanner"]);
        Assert.Equal("danger", controller.TempData["AdminHarvestBannerTone"]);
    }

    [Fact]
    public async Task RunNow_InvalidKindAndInvalidDuration_ReportsKindFirst()
    {
        var jobService = new StubArchidektCacheJobService();
        var controller = Build(NewStore(0), jobService: jobService);
        await controller.RunNow("url", 1, CancellationToken.None);
        Assert.Empty(jobService.Requests);
        Assert.Equal("Invalid run kind.", controller.TempData["AdminHarvestBanner"]);
        Assert.Equal("danger", controller.TempData["AdminHarvestBannerTone"]);
    }

    [Theory]
    [InlineData("bulk")]
    [InlineData("update")]
    public async Task RunNow_ActiveRun_ReportsNothingQueued(string kind)
    {
        var jobService = new StubArchidektCacheJobService { StartedNewJob = false };
        var controller = Build(NewStore(0), jobService: jobService);
        await controller.RunNow(kind, 900, CancellationToken.None);
        Assert.Single(jobService.Requests);
        Assert.Equal("A harvest run is already active. No new run was queued.", controller.TempData["AdminHarvestBanner"]);
        Assert.Equal("danger", controller.TempData["AdminHarvestBannerTone"]);
    }

    [Fact]
    public async Task HarvestIndex_RunNowForm_PostsKindSelectorWithAllowedKinds()
    {
        var html = await RenderPartialViewAsync("Index", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), includesStats: false));
        var formStart = html.IndexOf("<form", StringComparison.Ordinal);
        var formEnd = html.IndexOf("</form>", formStart, StringComparison.Ordinal) + "</form>".Length;
        var form = html[formStart..formEnd];
        Assert.Contains("id=\"runKind\" name=\"kind\"", form, StringComparison.Ordinal);
        var kindSelect = Regex.Match(form, "<select id=\"runKind\"[^>]*>(.*?)</select>", RegexOptions.Singleline);
        Assert.Equal(2, Regex.Matches(kindSelect.Groups[1].Value, "<option").Count);
        Assert.Contains("value=\"bulk\"", form, StringComparison.Ordinal);
        Assert.Contains("value=\"update\"", form, StringComparison.Ordinal);
        Assert.DoesNotContain("value=\"url\"", form, StringComparison.Ordinal);
        Assert.Contains("name=\"durationSeconds\"", form, StringComparison.Ordinal);
        Assert.Contains($"Update runs stop after {AdminHarvestViewModel.UpdateRunCapMinutes} minutes.", form, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HarvestRunLog_UpdateRun_RendersTriggerAndCounters()
    {
        var run = CreateHarvestRun() with { Kind = HarvestRunKind.Update, TriggerSource = HarvestTriggerSource.Manual, PagesPolled = 3, RefreshesRequeued = 2, RefreshesDrained = 1, NewIdsSeen = 4 };
        var html = await RenderPartialViewAsync("_HarvestRunLog", new[] { run });
        Assert.Contains("<td>Manual</td>", html, StringComparison.Ordinal);
        Assert.Contains("Pages 3, requeued 2, drained 1, new IDs 4", html, StringComparison.Ordinal);
        Assert.Equal(1, html.Split("&#x2014;", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public async Task HarvestRunLog_LegacyRun_RendersDashForTriggerAndCounters()
    {
        var html = await RenderPartialViewAsync("_HarvestRunLog", new[] { CreateHarvestRun() });
        Assert.Equal(3, html.Split("&#x2014;", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public async Task HarvestRunLog_PartialCounters_RendersDash()
    {
        var run = CreateHarvestRun() with { TriggerSource = HarvestTriggerSource.Scheduled, PagesPolled = 3 };
        var html = await RenderPartialViewAsync("_HarvestRunLog", new[] { run });
        Assert.DoesNotContain("Pages 3", html, StringComparison.Ordinal);
        Assert.Contains("<td>Scheduled</td>", html, StringComparison.Ordinal);
        Assert.Equal(2, html.Split("&#x2014;", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public async Task PauseSchedule_Pause_SetsSuccessBannerTone()
    {
        var controller = Build(NewStore(0));
        await controller.PauseSchedule(true, CancellationToken.None);
        Assert.Equal("Schedule paused.", controller.TempData["AdminHarvestBanner"]);
        Assert.Equal("success", controller.TempData["AdminHarvestBannerTone"]);
    }

    [Fact]
    public async Task Index_ReadsBannerToneIntoViewModel()
    {
        var controller = Build(NewStore(0));
        controller.TempData["AdminHarvestBanner"] = "Banner";
        controller.TempData["AdminHarvestBannerTone"] = "danger";
        var result = await controller.Index();
        var model = Assert.IsType<AdminHarvestViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal("Banner", model.LastBanner);
        Assert.True(model.LastBannerIsError);
    }

    [Theory]
    [InlineData(true, "admin-banner--danger", "alert")]
    [InlineData(false, "admin-banner--success", "status")]
    public async Task HarvestIndex_Banner_RendersToneAndRole(bool isError, string modifier, string role)
    {
        var html = await RenderPartialViewAsync("Index", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), false) with { LastBanner = "Banner <b>x</b>", LastBannerIsError = isError });
        Assert.Contains($"{modifier}\" role=\"{role}\"", html, StringComparison.Ordinal);
        Assert.Contains("data-harvest-action-banner", html, StringComparison.Ordinal);
        Assert.Contains("Banner &lt;b&gt;x&lt;/b&gt;", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>x</b>", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HarvestHealthStrip_RendersFourStatTiles()
    {
        var html = await RenderPartialViewAsync("_HarvestHealthStrip", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), true).Stats!);
        Assert.Equal(4, html.Split("admin-stat-tile\"", StringSplitOptions.None).Length - 1);
        Assert.Contains("health-database-size", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HarvestHealthStrip_BacklogFlag_IsWarningAlertBadge()
    {
        var stats = CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), true).Stats! with { Health = new HarvestHealthSignals(HarvestBacklogReason.AboveFloor, 100, 3, 0, false) };
        var html = await RenderPartialViewAsync("_HarvestHealthStrip", stats);
        Assert.Contains("admin-badge--warning", html, StringComparison.Ordinal);
        Assert.Contains("admin-badge--alert", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HarvestRunState.Queued, "admin-badge--neutral")]
    [InlineData(HarvestRunState.Running, "admin-badge--info")]
    [InlineData(HarvestRunState.Stopping, "admin-badge--warning")]
    [InlineData(HarvestRunState.Succeeded, "admin-badge--success")]
    [InlineData(HarvestRunState.Interrupted, "admin-badge--neutral")]
    [InlineData(HarvestRunState.Failed, "admin-badge--danger")]
    [InlineData(HarvestRunState.Cancelled, "admin-badge--warning")]
    public async Task HarvestRunLog_State_RendersTextBadge(HarvestRunState state, string modifier)
    {
        var html = await RenderPartialViewAsync("_HarvestRunLog", new[] { CreateHarvestRun() with { State = state } });
        Assert.Contains(modifier, html, StringComparison.Ordinal);
        Assert.Contains($">{state}</span>", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HarvestIndex_UsesSharedTabsCardsAndButtons()
    {
        var html = await RenderPartialViewAsync("Index", CreateHarvestViewModel(new[] { CreateHarvestRun() }, true));
        Assert.Contains("admin-tabs", html, StringComparison.Ordinal);
        Assert.Contains("admin-stack", html, StringComparison.Ordinal);
        Assert.Contains("admin-button--primary", html, StringComparison.Ordinal);
        Assert.Contains("admin-filter", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HarvestIndex_StatsUnavailable_RendersEmptyState()
    {
        var html = await RenderPartialViewAsync("Index", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), false));
        Assert.Contains("class=\"admin-empty\">Stats unavailable.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HarvestIndex_Stats_RendersPerKindLastAndNextRuns()
    {
        var stats = new HarvestStatsPayload(0, 0, 0, 0, 0, Array.Empty<HarvestRunRow>(), null, new(2026, 9, 23, 6, 0, 0, TimeSpan.Zero), new(2026, 9, 23, 10, 0, 0, TimeSpan.Zero), new(2026, 9, 23, 11, 45, 0, TimeSpan.Zero), new(2026, 9, 23, 12, 0, 0, TimeSpan.Zero), new HarvestHealthSignals(HarvestBacklogReason.None, 100, 3, 0, false));
        var document = await RenderIndexAsync(CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), true, new(15, false, DateTimeOffset.UtcNow), new(4, false, DateTimeOffset.UtcNow), stats));

        Assert.Equal("2026-09-23 06:00 UTC", document.QuerySelectorAll("#harvest-bulk-schedule dd")[1].TextContent.Trim());
        Assert.Equal("2026-09-23 10:00 UTC", document.QuerySelectorAll("#harvest-bulk-schedule dd")[2].TextContent.Trim());
        Assert.Equal("2026-09-23 11:45 UTC", document.QuerySelectorAll("#harvest-update-schedule dd")[1].TextContent.Trim());
        Assert.Equal("2026-09-23 12:00 UTC", document.QuerySelectorAll("#harvest-update-schedule dd")[2].TextContent.Trim());
        Assert.DoesNotContain("Last successful run:", document.DocumentElement.OuterHtml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HarvestIndex_SkipReasonCounts_RendersEachReasonInOrdinalOrder()
    {
        var stats = new HarvestStatsPayload(0, 0, 0, 0, 0, Array.Empty<HarvestRunRow>(), null, null, null, null, null, new HarvestHealthSignals(HarvestBacklogReason.None, 100, 3, 0, false))
        {
            SkipReasonCounts = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["wrong_size"] = 2,
                ["fetch_failure"] = 1,
            },
        };

        var html = await RenderPartialViewAsync("Index", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), true, stats: stats));
        var skipReasonsStart = html.IndexOf("id=\"harvest-skip-reasons\"", StringComparison.Ordinal);
        var fetchFailure = html.IndexOf("fetch_failure: 1", skipReasonsStart, StringComparison.Ordinal);
        var wrongSize = html.IndexOf("wrong_size: 2", skipReasonsStart, StringComparison.Ordinal);

        Assert.True(skipReasonsStart >= 0);
        Assert.True(fetchFailure >= 0 && fetchFailure < wrongSize);
    }

    [Fact]
    public async Task HarvestIndex_NoSkippedDecks_RendersNoneRecorded()
    {
        var html = await RenderPartialViewAsync("Index", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), true));

        Assert.Contains("Skipped decks: none recorded", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HarvestRunKind.Bulk, false, false, "Off")]
    [InlineData(HarvestRunKind.Bulk, true, true, "Paused")]
    [InlineData(HarvestRunKind.Bulk, true, false, "Pending")]
    [InlineData(HarvestRunKind.Update, false, false, "Off")]
    [InlineData(HarvestRunKind.Update, true, true, "Paused")]
    public async Task HarvestIndex_Stats_NoNextRun_RendersLiveScheduleState(HarvestRunKind kind, bool enabled, bool paused, string expected)
    {
        var stats = new HarvestStatsPayload(0, 0, 0, 0, 0, Array.Empty<HarvestRunRow>(), null, null, kind == HarvestRunKind.Bulk && (paused || !enabled) ? new DateTimeOffset(2026, 9, 23, 10, 0, 0, TimeSpan.Zero) : null, null, kind == HarvestRunKind.Update ? new DateTimeOffset(2026, 9, 23, 12, 0, 0, TimeSpan.Zero) : null, new HarvestHealthSignals(HarvestBacklogReason.None, 100, 3, 0, false));
        var bulk = kind == HarvestRunKind.Bulk ? new HarvestScheduleSnapshot(enabled ? 4 : null, paused, DateTimeOffset.UtcNow) : new HarvestScheduleSnapshot(4, false, DateTimeOffset.UtcNow);
        var update = kind == HarvestRunKind.Update ? new HarvestUpdateScheduleSnapshot(enabled ? 15 : null, paused, DateTimeOffset.UtcNow) : new HarvestUpdateScheduleSnapshot(15, false, DateTimeOffset.UtcNow);
        var html = await RenderPartialViewAsync("Index", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), true, update, bulk, stats));

        Assert.Equal(expected, new HtmlParser().ParseDocument(html).QuerySelectorAll($"#harvest-{kind.ToString().ToLowerInvariant()}-schedule dd")[2].TextContent.Trim());
    }

    private static HarvestRunRow CreateHarvestRun(string? errorMessage = null, DateTimeOffset? startedUtc = null)
        => new(Guid.NewGuid(), HarvestRunKind.Bulk, HarvestRunState.Failed, DateTimeOffset.Parse("2026-01-01T00:00:00Z"), startedUtc, null, 900, 2, 0, null, null, errorMessage, null, null, null, null, null, null);

    private static AdminHarvestViewModel CreateHarvestViewModel(IReadOnlyList<HarvestRunRow> runs, bool includesStats, HarvestUpdateScheduleSnapshot? updateSchedule = null, HarvestScheduleSnapshot? schedule = null, HarvestStatsPayload? stats = null)
        => new()
        {
            Schedule = schedule ?? new HarvestScheduleSnapshot(null, false, DateTimeOffset.Parse("2026-01-01T00:00:00Z")),
            UpdateSchedule = updateSchedule ?? DefaultUpdateSchedule,
            RecentRuns = runs,
            Stats = includesStats
                ? stats ?? new HarvestStatsPayload(0, 0, 0, 0, 0, runs, null, null, null, null, null, new HarvestHealthSignals(HarvestBacklogReason.None, 100, 3, 0, false))
                : null,
        };

    [Fact] public async Task MaintenanceDrain_Confirmed_StartsDrain() { var store = Preview(10, 0, 5); var runner = new StubHarvestMaintenanceRunner(); var controller = Build(store, maintenanceRunner: runner); var result = await controller.MaintenanceDrain(true); Assert.Equal(new[] { HarvestMaintenanceOperation.Drain }, runner.Started); AssertRedirect(result); Assert.Equal(0, store.MaintenancePreviewCalls); Assert.Equal("Retention drain started. The Harvest maintenance card shows its progress.", Banner(controller)); }
    [Fact] public async Task MaintenanceDrain_NotConfirmed_DoesNotStart() { var logger = new CapturingLogger<AdminHarvestController>(); var store = Preview(10, 0, 5); var runner = new StubHarvestMaintenanceRunner(); var controller = Build(store, maintenanceRunner: runner, logger: logger); AssertRedirect(await controller.MaintenanceDrain(false)); Assert.Empty(runner.Started); Assert.Equal("Tick the confirmation box to start Retention drain.", Banner(controller)); Assert.Equal(0, store.MaintenancePreviewCalls); AssertRefusal(logger, HarvestMaintenanceOperation.Drain, "not_confirmed"); }
    [Fact] public async Task MaintenanceDrain_CrossOrigin_Returns403() { var runner = new StubHarvestMaintenanceRunner(); var result = await Build(Preview(0, 0, 0), crossOrigin: true, maintenanceRunner: runner).MaintenanceDrain(true); AssertForbidden(result); Assert.Empty(runner.Started); }
    [Fact] public void MaintenanceDrain_IsPostWithAntiforgery() { var method = typeof(AdminHarvestController).GetMethod("MaintenanceDrain")!; Assert.Contains(method.GetCustomAttributes(typeof(HttpPostAttribute), false), attribute => ((HttpPostAttribute)attribute).Template == "maintenance/drain"); Assert.Single(method.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false)); }
    [Fact] public async Task Index_MaintenanceState_PassesRunnerStatus() { var status = MaintenanceStatusFixtures.For("running", DateTimeOffset.UtcNow); var result = await Build(NewStore(0), maintenanceRunner: new StubHarvestMaintenanceRunner { Status = status }).Index(); var model = Assert.IsType<AdminHarvestViewModel>(Assert.IsType<ViewResult>(result).Model); Assert.Same(status, model.Maintenance); Assert.InRange(model.MaintenanceAsOfUtc, DateTimeOffset.UtcNow.AddSeconds(-5), DateTimeOffset.UtcNow.AddSeconds(5)); }
    [Theory]
    [InlineData("idle")]
    [InlineData("starting")]
    [InlineData("running")]
    [InlineData("stalled")]
    [InlineData("stop-requested")]
    [InlineData("completed")]
    [InlineData("disk-probe-unavailable")]
    [InlineData("disk-floor")]
    [InlineData("marker-backfill-pending")]
    [InlineData("no-progress")]
    [InlineData("stopped")]
    [InlineData("interrupted")]
    [InlineData("failed")]
    [InlineData("refused")]
    public async Task IndexView_MaintenanceState_RendersOperatorText(string token)
    {
        var now = MaintenanceStatusFixtures.CanonicalNow(token);
        var status = MaintenanceStatusFixtures.For(token, now);
        var text = HarvestMaintenanceStatusText.Describe(status, now);
        var html = System.Net.WebUtility.HtmlDecode(await RenderPartialViewAsync("Index", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), false) with { Maintenance = status, MaintenanceAsOfUtc = now }));
        Assert.Contains($"data-maintenance-state=\"{token}\"", html);
        Assert.Contains($"data-maintenance-active=\"{text.IsActive.ToString().ToLowerInvariant()}\"", html);
        Assert.Contains($"admin-banner--{text.Tone}", html);
        Assert.Contains(text.Headline, html);
        foreach (var detail in text.Details) Assert.Contains(detail, html);
    }
    [Fact] public async Task IndexView_Idle_RendersMaintenanceCardWithDrainForm() { var html = await RenderPartialViewAsync("Index", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), false) with { Maintenance = HarvestMaintenanceStatus.Idle }); Assert.Contains("id=\"harvest-maintenance\"", html); Assert.Contains("data-maintenance-state=\"idle\"", html); Assert.Contains("data-maintenance-operation=\"drain\"", html); Assert.Contains("name=\"confirmed\"", html); }
    [Fact] public async Task MaintenancePurge_Confirmed_StartsPurge() { var runner = new StubHarvestMaintenanceRunner(); var controller = Build(Preview(10, 3, 5), maintenanceRunner: runner); AssertRedirect(await controller.MaintenancePurge(true)); Assert.Equal(new[] { HarvestMaintenanceOperation.Purge }, runner.Started); }
    [Fact] public async Task MaintenanceRefetch_Confirmed_StartsRefetch() { var runner = new StubHarvestMaintenanceRunner(); var store = Preview(0, 0, 16000); var controller = Build(store, maintenanceRunner: runner); AssertRedirect(await controller.MaintenanceRefetch(true)); Assert.Equal(new[] { HarvestMaintenanceOperation.Refetch }, runner.Started); Assert.Equal(0, store.MaintenancePreviewCalls); Assert.Equal("Refetch started. The Harvest maintenance card shows its progress.", Banner(controller)); }
    [Fact] public async Task MaintenancePurge_NotConfirmed_DoesNotStart() { var logger = new CapturingLogger<AdminHarvestController>(); var store = Preview(0, 0, 16000); var runner = new StubHarvestMaintenanceRunner(); var controller = Build(store, maintenanceRunner: runner, logger: logger); AssertRedirect(await controller.MaintenancePurge(false)); Assert.Empty(runner.Started); Assert.Equal("Tick the confirmation box to start Purge.", Banner(controller)); Assert.Equal(0, store.MaintenancePreviewCalls); AssertRefusal(logger, HarvestMaintenanceOperation.Purge, "not_confirmed"); }
    [Fact] public async Task MaintenanceRefetch_NotConfirmed_DoesNotStart() { var logger = new CapturingLogger<AdminHarvestController>(); var store = Preview(0, 0, 16000); var runner = new StubHarvestMaintenanceRunner(); var controller = Build(store, maintenanceRunner: runner, logger: logger); AssertRedirect(await controller.MaintenanceRefetch(false)); Assert.Empty(runner.Started); Assert.Equal("Tick the confirmation box to start Refetch.", Banner(controller)); Assert.Equal(0, store.MaintenancePreviewCalls); AssertRefusal(logger, HarvestMaintenanceOperation.Refetch, "not_confirmed"); }
    [Theory]
    [InlineData(true, "Purge is already running. Nothing new was started.")]
    [InlineData(false, "A maintenance run is already starting or running. Nothing new was started.")]
    public async Task MaintenanceStart_RunnerBusy_ShowsInfoBanner(bool running, string expected)
    {
        var runner = new StubHarvestMaintenanceRunner { TryStartResult = HarvestMaintenanceStartResult.AlreadyActive, Status = running ? new HarvestMaintenanceStatus { State = HarvestMaintenanceRunState.Running, Operation = HarvestMaintenanceOperation.Purge } : HarvestMaintenanceStatus.Idle };
        var controller = Build(Preview(), maintenanceRunner: runner);
        AssertRedirect(await controller.MaintenanceDrain(true));
        Assert.Empty(runner.Started);
        Assert.Equal(expected, Banner(controller));
        Assert.Equal("info", controller.TempData["AdminHarvestBannerTone"]);
    }

    [Fact]
    public async Task MaintenanceStart_RunnerBusyStarting_ShowsStartingBanner()
    {
        var runner = new StubHarvestMaintenanceRunner { TryStartResult = HarvestMaintenanceStartResult.AlreadyActive, Status = MaintenanceStatusFixtures.For("starting", MaintenanceStatusFixtures.CanonicalNow("starting")) };
        var controller = Build(Preview(), maintenanceRunner: runner);
        AssertRedirect(await controller.MaintenanceDrain(true));
        Assert.Empty(runner.Started);
        Assert.Equal("Retention drain is already starting. Nothing new was started.", Banner(controller));
        Assert.Equal("info", controller.TempData["AdminHarvestBannerTone"]);
    }

    [Fact]
    public async Task HarvestIndex_InfoBanner_RendersInfoToneWithStatusRole()
    {
        var controller = Build(Preview());
        controller.TempData["AdminHarvestBanner"] = "Already starting.";
        controller.TempData["AdminHarvestBannerTone"] = "info";
        var result = Assert.IsType<ViewResult>(await controller.Index(default));
        var model = Assert.IsType<AdminHarvestViewModel>(result.Model);
        Assert.True(model.LastBannerIsInfo);
        var html = await RenderPartialViewAsync("Index", model);
        Assert.Contains("admin-banner--info", html);
        Assert.Contains("role=\"status\">Already starting.</div>", html);
    }

    [Fact] public void MaintenanceStop_Running_RequestsStop() { var runner = new StubHarvestMaintenanceRunner { Status = new HarvestMaintenanceStatus { State = HarvestMaintenanceRunState.Running, Operation = HarvestMaintenanceOperation.Drain, StartedUtc = DateTimeOffset.UtcNow } }; var controller = Build(NewStore(0), maintenanceRunner: runner); AssertRedirect(controller.MaintenanceStop()); Assert.Equal(1, runner.RequestStopCalls); Assert.Equal("Stop requested — finishing current batch.", Banner(controller)); Assert.Equal("info", controller.TempData["AdminHarvestBannerTone"]); }
    [Fact] public void MaintenanceStop_Idle_ShowsNothingToStop() { var runner = new StubHarvestMaintenanceRunner(); var controller = Build(NewStore(0), maintenanceRunner: runner); AssertRedirect(controller.MaintenanceStop()); Assert.Equal(1, runner.RequestStopCalls); Assert.Equal("Nothing to stop.", Banner(controller)); }
    [Fact]
    public async Task MaintenancePreview_ShowsFourCountsWithAsOfTime()
    {
        var controller = Build(Preview(176000, 11000, 16000, queued: 900));
        AssertRedirect(await controller.MaintenancePreview(default));
        Assert.Matches(@"^Retention excess: 176000; purge candidates: 11000; refetch candidates: 16000; queued for refetch: 900 \(counts as of \d{2}:\d{2}:\d{2} UTC\)\.$", Banner(controller));
    }

    [Fact]
    public async Task MaintenancePreview_Timeout_ShowsTimedOutAfterSeconds()
    {
        await AssertPreviewTimeoutAsync(new Exception("wrapped", new TimeoutException()));
    }

    [Fact]
    public async Task MaintenancePreview_SqlStateQueryCanceled_ShowsTimedOut()
    {
        await AssertPreviewTimeoutAsync(new Exception("wrapped", new FakeDbException()));
    }

    private static async Task AssertPreviewTimeoutAsync(Exception exception)
    {
        var store = Preview();
        store.MaintenancePreviewException = exception;
        var controller = Build(store);
        AssertRedirect(await controller.MaintenancePreview(default));
        Assert.Matches(@"^Preview timed out after \d+ s\.$", Banner(controller));
        Assert.Equal("danger", controller.TempData["AdminHarvestBannerTone"]);
    }

    private sealed class FakeDbException : System.Data.Common.DbException
    {
        public override string SqlState => "57014";
    }

    [Theory]
    [InlineData("idle")]
    [InlineData("starting")]
    [InlineData("running")]
    [InlineData("stalled")]
    [InlineData("stop-requested")]
    [InlineData("completed")]
    [InlineData("disk-probe-unavailable")]
    [InlineData("disk-floor")]
    [InlineData("marker-backfill-pending")]
    [InlineData("no-progress")]
    [InlineData("stopped")]
    [InlineData("interrupted")]
    [InlineData("failed")]
    [InlineData("refused")]
    public async Task MaintenanceStatus_State_ReturnsDescribedJson(string token)
    {
        var now = DateTimeOffset.UtcNow;
        var status = MaintenanceStatusFixtures.For(token, now);
        var controller = Build(Preview(), maintenanceRunner: new StubHarvestMaintenanceRunner { Status = status });
        var value = Assert.IsType<HarvestMaintenanceStatusView>(Assert.IsType<JsonResult>(await controller.MaintenanceStatus(default)).Value);
        var expected = HarvestMaintenanceStatusText.Describe(status, now);
        Assert.Equal(token, value.State);
        Assert.Equal(expected.Tone, value.Tone);
        Assert.Equal(expected.Headline, value.Headline);
        Assert.Equal(expected.Details, value.Details);
        Assert.Equal(expected.IsActive, value.IsActive);
        var json = System.Text.Json.JsonSerializer.SerializeToElement(value, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.Equal(new[] { "details", "headline", "isActive", "state", "tone" }, json.EnumerateObject().Select(property => property.Name).OrderBy(name => name));
    }

    [Fact]
    public async Task MaintenanceStatus_CrossOrigin_Returns403()
    {
        AssertForbidden(await Build(Preview(), crossOrigin: true).MaintenanceStatus(default));
    }

    [Fact]
    public async Task MaintenanceStatus_IsGetWithNoStore()
    {
        var method = typeof(AdminHarvestController).GetMethod("MaintenanceStatus")!;
        var attribute = Assert.Single(method.GetCustomAttributes(typeof(HttpGetAttribute), false).Cast<HttpGetAttribute>());
        Assert.Equal("maintenance/status", attribute.Template);
        var controller = Build(Preview());
        await controller.MaintenanceStatus(default);
        Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task IndexView_StartForms_CarryOperatorLabel()
    {
        var html = await RenderPartialViewAsync("Index", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), false) with { Maintenance = HarvestMaintenanceStatus.Idle });
        var document = new HtmlParser().ParseDocument(html);
        var forms = document.QuerySelectorAll("form[data-maintenance-label]");
        Assert.Equal(5, forms.Length);
        foreach (var pair in new[] { ("backfill", "Marker backfill"), ("purge", "Purge"), ("drain", "Retention drain"), ("refetch", "Refetch"), ("backfill-source-harvested-utc", "Source timestamp backfill") })
        {
            Assert.Equal(pair.Item2, Assert.Single(forms, form => form.GetAttribute("data-maintenance-operation") == pair.Item1).GetAttribute("data-maintenance-label"));
        }
    }
    [Fact] public async Task MaintenancePreview_Unavailable_ShowsError() { var controller = Build(Preview(null)); AssertRedirect(await controller.MaintenancePreview(default)); Assert.Equal("Maintenance counts are unavailable.", Banner(controller)); Assert.True((bool)controller.TempData["AdminHarvestBannerTone"]!.Equals("danger")); }
    [Fact]
    public void MaintenanceActions_ArePostWithAntiforgery()
    {
        foreach (var action in new[] { "MaintenancePurge", "MaintenanceRefetch", "MaintenanceStop", "MaintenancePreview", "MaintenanceBackfillSourceHarvestedUtc" })
        {
            var method = typeof(AdminHarvestController).GetMethod(action)!;
            Assert.Single(method.GetCustomAttributes(typeof(HttpPostAttribute), false));
            Assert.Single(method.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false));
        }
    }
    [Fact] public async Task MaintenanceActions_CrossOrigin_Return403() { var runner = new StubHarvestMaintenanceRunner(); var controller = Build(Preview(0, 0, 0), crossOrigin: true, maintenanceRunner: runner); foreach (var result in new IActionResult[] { await controller.MaintenancePurge(true), await controller.MaintenanceRefetch(true), await controller.MaintenanceBackfillSourceHarvestedUtc(true), controller.MaintenanceStop(), await controller.MaintenancePreview(default) }) AssertForbidden(result); Assert.Empty(runner.Started); Assert.Equal(0, runner.RequestStopCalls); }
    [Fact] public async Task IndexView_Running_ShowsStopAndDisablesStarts() { var now = MaintenanceStatusFixtures.CanonicalNow("running"); var html = System.Net.WebUtility.HtmlDecode(await RenderPartialViewAsync("Index", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), false) with { Maintenance = MaintenanceStatusFixtures.For("running", now), MaintenanceAsOfUtc = now })); Assert.Contains("data-maintenance-state=\"running\"", html); Assert.Contains("Retention drain running.", html); Assert.Contains("data-maintenance-operation=\"stop\"", html); Assert.Equal(5, Regex.Matches(html, "disabled=\"disabled\"").Count); }

    [Fact]
    public void Commanders_Sort_NextDirectionUsesAscendingForInactiveNameColumn()
        => Assert.Equal("asc", CommanderGridQuery.Default.NextDirectionToken(CommanderSortColumn.Name));

    [Theory]
    [InlineData(true, "asc")]
    [InlineData(false, "desc")]
    public void Commanders_Sort_NextDirectionReversesActiveColumn(bool descending, string expected)
    {
        var query = CommanderGridQuery.FromRequest(null, "name", descending ? "desc" : "asc");
        Assert.Equal(expected, query.NextDirectionToken(CommanderSortColumn.Name));
    }

    [Fact]
    public void Commanders_Sort_IsActiveMatchesSelectedColumn()
    {
        var query = CommanderGridQuery.FromRequest(null, "last_processed", "asc");
        Assert.True(query.IsActive(CommanderSortColumn.LastProcessed));
        Assert.False(query.IsActive(CommanderSortColumn.Name));
    }

    [Fact]
    public async Task Commanders_Sort_ControllerPassesNameAscendingQuery()
    {
        var store = NewStore(3);
        var result = await Build(store, crossOrigin: false).Commanders(sortBy: "name", sortDir: "asc");
        Assert.IsType<PartialViewResult>(result);
        Assert.Equal("name", store.LastCommanderGridQuery!.SortByToken);
        Assert.Equal("asc", store.LastCommanderGridQuery.SortDirToken);
    }

    [Fact]
    public async Task Commanders_Sort_ControllerPassesLastProcessedDescendingQuery()
    {
        var store = NewStore(3);
        await Build(store, crossOrigin: false).Commanders(sortBy: "last_processed", sortDir: "desc");
        Assert.Equal("last_processed", store.LastCommanderGridQuery!.SortByToken);
    }

    [Fact]
    public async Task CommandersGrid_Sort_DefaultRendersActiveDeckCountAndAriaSort()
    {
        var html = await RenderPartialViewAsync("_CommandersGrid", CreateSortGridModel(CommanderGridQuery.Default));
        AssertHeaderSort(html, "deck_count", "descending", active: true);
        AssertHeaderSort(html, "name", "none");
        AssertHeaderSort(html, "last_processed", "none");
    }

    [Fact]
    public async Task CommandersGrid_Sort_NameAscendingRendersAriaSortAndNextDirection()
    {
        var html = await RenderPartialViewAsync("_CommandersGrid", CreateSortGridModel(CommanderGridQuery.FromRequest("Te", "name", "asc")));
        AssertHeaderNextDirection(html, "name", "desc");
        AssertHeaderSort(html, "name", "ascending", active: true);
        AssertHeaderSort(html, "deck_count", "none");
        AssertHeaderSort(html, "last_processed", "none");
    }

    [Fact]
    public async Task CommandersGrid_Sort_PaginationPreservesQueryState()
    {
        var html = await RenderPartialViewAsync("_CommandersGrid", CreateSortGridModel(CommanderGridQuery.FromRequest("Te", "last_processed", "desc")));
        Assert.Contains("data-search=\"Te\"", html, StringComparison.Ordinal);
        Assert.Contains("data-sort-by=\"last_processed\"", html, StringComparison.Ordinal);
        Assert.Contains("data-sort-dir=\"desc\"", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("deck_count", "desc", "asc", "asc", "desc")]
    [InlineData("name", "asc", "desc", "desc", "desc")]
    public async Task CommandersGrid_Sort_RendersNextDirectionPerHeader(string sortBy, string sortDir, string expectedName, string expectedDeckCount, string expectedLastProcessed)
    {
        var html = await RenderPartialViewAsync("_CommandersGrid", CreateSortGridModel(CommanderGridQuery.FromRequest(null, sortBy, sortDir)));

        AssertHeaderNextDirection(html, "name", expectedName);
        AssertHeaderNextDirection(html, "deck_count", expectedDeckCount);
        AssertHeaderNextDirection(html, "last_processed", expectedLastProcessed);
    }

    private static void AssertHeaderSort(string html, string column, string expectedAriaSort, bool active = false)
    {
        var match = FindSortHeader(html, column);
        Assert.Contains($"aria-sort=\"{expectedAriaSort}\"", match.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("@if", html, StringComparison.Ordinal);
        if (active)
        {
            Assert.Single(Regex.Matches(match.Value, "<span class=\"admin-table__sort-indicator\" aria-hidden=\"true\">").Cast<Match>());
        }
        else
        {
            Assert.DoesNotContain("admin-table__sort-indicator", match.Value, StringComparison.Ordinal);
        }
    }

    private static Match FindSortHeader(string html, string column)
    {
        var match = Regex.Match(html, $"<th(?:(?!</th>).)*data-sort-column=\\\"{Regex.Escape(column)}\\\"(?:(?!</th>).)*</th>", RegexOptions.Singleline);
        Assert.True(match.Success, $"Missing sort header for {column}.");
        return match;
    }

    private static void AssertHeaderNextDirection(string html, string column, string expected)
        => Assert.Contains($"data-sort-next-dir=\"{expected}\"", FindSortHeader(html, column).Value, StringComparison.Ordinal);

    private static CommandersGridViewModel CreateSortGridModel(CommanderGridQuery query)
        => new()
        {
            Query = query,
            DeckPage = 1,
            DeckPageSize = 1,
            DeckTotalCount = 2,
            HarvestedCommanders = new[] { new HarvestedCommanderRow("Commander One", 1, null) },
        };

    private static FakeCategoryKnowledgeStore NewStore(int distinctProcessedCommanderCount)
        => new()
        {
            DistinctProcessedCommanderCount = distinctProcessedCommanderCount,
            PagedCommandersResult = new[]
            {
                new HarvestedCommanderRow("Commander One", 3, "2026-01-01T00:00:00.0000000Z"),
                new HarvestedCommanderRow("Commander Two", 2, "2026-01-02T00:00:00.0000000Z"),
                new HarvestedCommanderRow("Commander Three", 1, "2026-01-03T00:00:00.0000000Z"),
            },
        };

    [Fact]
    public async Task ExportCommanders_SameOriginPost_ReturnsCsvFile()
    {
        var file = await ExportFileAsync(NewStore(0));
        Assert.Equal("text/csv; charset=utf-8", file.ContentType);
        Assert.True(file.FileContents.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()));
    }

    [Fact]
    public async Task ExportCommanders_ReturnsTimestampedCsvFileName()
    {
        var file = await ExportFileAsync(NewStore(0));

        Assert.Matches(@"^harvested-commanders-\d{8}-\d{6}\.csv$", file.FileDownloadName);
    }

    [Fact]
    public async Task ExportCommanders_CrossOrigin_ReturnsForbiddenWithoutStoreRead()
    {
        var store = NewStore(0);
        var result = await Build(store, crossOrigin: true).ExportCommanders(cancellationToken: CancellationToken.None);

        AssertForbidden(result);
        Assert.Equal(0, store.GetAllFilteredProcessedCommandersCalls);
    }

    [Fact]
    public async Task ExportCommanders_RequestParameters_PassesNormalizedGridQueryToStore()
    {
        var store = NewStore(0);
        await Build(store).ExportCommanders(search: "tef", sortBy: "last_processed", sortDir: "asc", cancellationToken: CancellationToken.None);

        Assert.Equal(CommanderGridQuery.FromRequest("tef", "last_processed", "asc"), store.LastCommanderGridQuery);
    }

    [Fact]
    public async Task ExportCommanders_NoMatches_ReturnsHeaderOnly()
    {
        var store = NewStore(0);
        store.AllFilteredCommandersResult = Array.Empty<HarvestedCommanderRow>();
        var file = await ExportFileAsync(store);

        Assert.Equal("rank,commander,decks_categorized,last_processed_utc\n", Encoding.UTF8.GetString(file.FileContents[Encoding.UTF8.GetPreamble().Length..]));
    }

    [Fact]
    public async Task ExportCommanders_RequestsOneMoreThanMaximumRows()
    {
        var store = NewStore(0);
        await Build(store).ExportCommanders(cancellationToken: CancellationToken.None);

        Assert.Equal(AdminHarvestController.MaxCommanderExportRows + 1, store.LastExportMaxRows);
    }

    [Fact]
    public async Task ExportCommanders_ExactlyAtCap_IsComplete()
    {
        var store = NewStore(0);
        store.AllFilteredCommandersResult = ExportRows(AdminHarvestController.MaxCommanderExportRows);
        var file = await ExportFileAsync(store);

        Assert.Equal(AdminHarvestController.MaxCommanderExportRows + 1, CsvLineCount(file));
        Assert.DoesNotContain("truncated", file.FileDownloadName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExportCommanders_OverCap_TruncatesRowsAndMarksFileName()
    {
        var store = NewStore(0);
        store.AllFilteredCommandersResult = ExportRows(AdminHarvestController.MaxCommanderExportRows + 1);
        var file = await ExportFileAsync(store);

        Assert.Equal(AdminHarvestController.MaxCommanderExportRows + 1, CsvLineCount(file));
        Assert.Contains("truncated-first-" + AdminHarvestController.MaxCommanderExportRows, file.FileDownloadName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ExportCommanders_HasPostRouteAndValidateAntiForgeryTokenAttributes()
    {
        var method = typeof(AdminHarvestController).GetMethod(nameof(AdminHarvestController.ExportCommanders))!;

        Assert.Equal("commanders/export", Assert.IsType<HttpPostAttribute>(method.GetCustomAttributes(typeof(HttpPostAttribute), false).Single()).Template);
        Assert.Single(method.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false));
    }

    [Fact]
    public async Task ExportCommanders_UsesStoreResultForCsvRows()
    {
        var store = NewStore(0);
        store.AllFilteredCommandersResult = new[] { new HarvestedCommanderRow("Tef", 7, null) };
        var file = await ExportFileAsync(store);

        Assert.Contains("1,\"Tef\",7,", Encoding.UTF8.GetString(file.FileContents), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportCommanders_PerformsOneUnpagedStoreRead()
    {
        var store = NewStore(0);
        await Build(store).ExportCommanders(cancellationToken: CancellationToken.None);

        Assert.Equal(1, store.GetAllFilteredProcessedCommandersCalls);
    }

    private static IReadOnlyList<HarvestedCommanderRow> ExportRows(int count)
        => Enumerable.Range(1, count).Select(index => new HarvestedCommanderRow($"Commander {index}", index, null)).ToArray();

    private static int CsvLineCount(FileContentResult file)
        => Encoding.UTF8.GetString(file.FileContents[Encoding.UTF8.GetPreamble().Length..]).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;

    private static void AssertForbidden(IActionResult result)
    {
        var obj = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
    }

    [Fact]
    public async Task SubmitUrl_RecordsUrlRunWithManualTrigger()
    {
        var runStore = new StubHarvestRunStore();
        var controller = Build(NewStore(distinctProcessedCommanderCount: 0), runStore: runStore);
        await controller.SubmitUrl("https://archidekt.com/decks/123", CancellationToken.None);
        Assert.Single(runStore.Inserted);
        Assert.Equal((HarvestRunKind.Url, HarvestTriggerSource.Manual), runStore.Inserted[0]);
    }

    [Theory]
    [InlineData("not_commander_format")]
    [InlineData("no_commander")]
    [InlineData("wrong_size")]
    public async Task SubmitUrl_IllegalDeck_RejectsWithoutPersisting(string expectedReason)
    {
        var store = NewStore(distinctProcessedCommanderCount: 0);
        var runStore = new StubHarvestRunStore();
        var importer = new StubArchidektDeckImporter { Entries = IllegalEntries(expectedReason) };
        importer.Metadata = expectedReason == "not_commander_format"
            ? LegalCommanderDeck.Metadata() with { DeckFormat = 1 }
            : LegalCommanderDeck.Metadata();
        var controller = Build(store, importer: importer, runStore: runStore);

        await controller.SubmitUrl("https://archidekt.com/decks/123", CancellationToken.None);

        Assert.Equal(0, store.PersistObservedCategoriesCalls);
        var rejected = Assert.Single(store.RejectedUrlDecks);
        Assert.Equal("archidekt_url:https://archidekt.com/decks/123", rejected.Source);
        Assert.Equal("123", rejected.DeckId);
        Assert.Equal(expectedReason, rejected.SkipReason);
        Assert.Null(store.LastUrlDeckId);
        Assert.Equal((HarvestRunState.Failed, $"Rejected: {expectedReason}"), runStore.StateUpdates.Last());
        Assert.Equal("danger", controller.TempData["AdminHarvestBannerTone"]);
    }

    [Fact]
    public async Task UrlImport_ArchivedOutcome_ShowsArchivedBanner_RunFailed_NoMarkProcessed()
    {
        var store = NewStore(distinctProcessedCommanderCount: 0);
        store.UrlImportArchived = true;
        var runStore = new StubHarvestRunStore();
        var importer = new StubArchidektDeckImporter { Entries = LegalCommanderDeck.Complete(new[] { new DeckEntry { Name = "Sol Ring", NormalizedName = "Sol Ring", Category = "Ramp", Quantity = 1, Board = "mainboard" } }) };
        var controller = Build(store, importer: importer, runStore: runStore);

        await controller.SubmitUrl("https://archidekt.com/decks/123", CancellationToken.None);

        Assert.Equal("Deck is archived; re-harvest via listings.", controller.TempData["AdminHarvestBanner"]);
        Assert.Equal("danger", controller.TempData["AdminHarvestBannerTone"]);
        Assert.Equal((HarvestRunState.Failed, "Rejected: archived"), runStore.StateUpdates.Last());
        Assert.Null(store.LastUrlDeckId);
        Assert.Equal(0, store.PersistObservedCategoriesCalls);
        Assert.Empty(store.RejectedUrlDecks);
        Assert.Equal("https://archidekt.com/decks/123", Assert.Single(store.UrlImportCalls).Url);
    }

    [Fact]
    public async Task UrlImport_NotArchived_PersistsAndMarksProcessed()
    {
        var store = NewStore(distinctProcessedCommanderCount: 0);
        var importer = new StubArchidektDeckImporter { Entries = LegalCommanderDeck.Complete(new[] { new DeckEntry { Name = "Sol Ring", NormalizedName = "Sol Ring", Category = "Ramp", Quantity = 1, Board = "mainboard" } }) };
        var runStore = new StubHarvestRunStore();
        var controller = Build(store, importer: importer, runStore: runStore);

        await controller.SubmitUrl("https://archidekt.com/decks/123", CancellationToken.None);

        Assert.Same(importer.Entries, Assert.Single(store.UrlImportCalls).Entries);
        Assert.Empty(store.RejectedUrlDecks);
        Assert.Equal("123", store.LastUrlDeckId);
        Assert.Equal(HarvestRunState.Succeeded, runStore.StateUpdates.Last().State);
    }

    [Fact]
    public async Task SubmitUrl_MetadataBearingImport_PassesMetadataToStore()
    {
        var store = NewStore(distinctProcessedCommanderCount: 0);
        var metadata = new ArchidektDeckMetadata(3, DeckLegality.CommanderDeckFormat, true, DateTimeOffset.Parse("2026-01-01T00:00:00Z"), DateTimeOffset.Parse("2026-01-02T00:00:00Z"), DateTimeOffset.Parse("2026-01-03T00:00:00Z"));
        var importer = new StubArchidektDeckImporter { Entries = LegalCommanderDeck.Complete(Array.Empty<DeckEntry>()), Metadata = metadata };
        var controller = Build(store, importer: importer);

        await controller.SubmitUrl("https://archidekt.com/decks/123", CancellationToken.None);

        Assert.Equal("123", store.LastUrlDeckId);
        Assert.Same(metadata, store.LastUrlMetadata);
    }

    [Fact]
    public async Task SubmitUrl_CommanderBoard_RecordsCommanderAndBanner()
    {
        var store = NewStore(distinctProcessedCommanderCount: 0);
        var importer = new StubArchidektDeckImporter
        {
            Entries = LegalCommanderDeck.Complete(new[]
            {
                new DeckEntry { Name = "Kenrith, the Returned King", NormalizedName = "Kenrith, the Returned King", Board = "commander", Quantity = 1 },
                new DeckEntry { Name = "Sol Ring", NormalizedName = "Sol Ring", Category = "Ramp", Board = "mainboard", Quantity = 1 },
            }),
        };
        var controller = Build(store, importer: importer);

        await controller.SubmitUrl("https://archidekt.com/decks/123", CancellationToken.None);

        Assert.Equal("Kenrith, the Returned King", store.LastUrlCommanderName);
        Assert.Equal("Harvested Kenrith, the Returned King: 3 new observations.", controller.TempData["AdminHarvestBanner"]);
    }

    private static async Task<FileContentResult> ExportFileAsync(ICategoryKnowledgeStore store)
        => Assert.IsType<FileContentResult>(await Build(store).ExportCommanders(cancellationToken: CancellationToken.None));

    [Theory]
    [InlineData(15, false)]
    [InlineData(30, false)]
    [InlineData(60, false)]
    [InlineData(120, false)]
    [InlineData(null, false)]
    public async Task SaveUpdateSchedule_AllowedInterval_SavesReloadsAndConfirms(int? intervalMinutes, bool paused)
    {
        var updateStore = new StubHarvestUpdateScheduleStore();
        var updateCache = new StubHarvestUpdateScheduleCache();
        var controller = Build(NewStore(0), updateScheduleStore: updateStore, updateScheduleCache: updateCache);
        await controller.SaveUpdateSchedule(intervalMinutes, CancellationToken.None);
        Assert.Equal([(intervalMinutes, paused)], updateStore.Saves);
        Assert.Equal(1, updateCache.ReloadCount);
        Assert.Equal("Update schedule updated.", controller.TempData["AdminHarvestBanner"]);
        Assert.Equal("success", controller.TempData["AdminHarvestBannerTone"]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(45)]
    [InlineData(90)]
    [InlineData(240)]
    [InlineData(-15)]
    [InlineData(2)]
    public async Task SaveUpdateSchedule_IntervalOutsideAllowList_RejectsWithoutWrite(int intervalMinutes)
    {
        var updateStore = new StubHarvestUpdateScheduleStore();
        var updateCache = new StubHarvestUpdateScheduleCache();
        var controller = Build(NewStore(0), updateScheduleStore: updateStore, updateScheduleCache: updateCache);
        await controller.SaveUpdateSchedule(intervalMinutes, CancellationToken.None);
        Assert.Empty(updateStore.Saves); Assert.Equal(0, updateCache.ReloadCount);
        Assert.Equal("Invalid update interval.", controller.TempData["AdminHarvestBanner"]);
        Assert.Equal("danger", controller.TempData["AdminHarvestBannerTone"]);
    }

    [Fact]
    public async Task SaveUpdateSchedule_UnparseableInput_RejectsWithoutWrite()
    {
        var updateStore = new StubHarvestUpdateScheduleStore(); var updateCache = new StubHarvestUpdateScheduleCache();
        var controller = Build(NewStore(0), updateScheduleStore: updateStore, updateScheduleCache: updateCache);
        controller.ModelState.AddModelError("intervalMinutes", "invalid");
        await controller.SaveUpdateSchedule(null, CancellationToken.None);
        Assert.Empty(updateStore.Saves); Assert.Equal(0, updateCache.ReloadCount);
        Assert.Equal("Invalid update interval.", controller.TempData["AdminHarvestBanner"]);
    }

    [Theory]
    [InlineData(30, false, true, "Update schedule paused.")]
    [InlineData(60, true, false, "Update schedule resumed.")]
    public async Task PauseUpdateSchedule_PreservesIntervalAndSetsPaused(int interval, bool currentPaused, bool paused, string message)
    {
        var updateStore = new StubHarvestUpdateScheduleStore();
        var updateCache = new StubHarvestUpdateScheduleCache { Current = new(interval, currentPaused, DateTimeOffset.MinValue) };
        var controller = Build(NewStore(0), updateScheduleStore: updateStore, updateScheduleCache: updateCache);
        await controller.PauseUpdateSchedule(paused, CancellationToken.None);
        Assert.Equal(1, updateStore.PauseWriteCount); Assert.Equal(1, updateCache.ReloadCount);
        Assert.Equal(message, controller.TempData["AdminHarvestBanner"]);
    }

    [Fact]
    public async Task PauseUpdateSchedule_DoubleSubmit_WritesSameAbsoluteState()
    {
        var updateStore = new StubHarvestUpdateScheduleStore(); var updateCache = new StubHarvestUpdateScheduleCache { Current = new(15, false, DateTimeOffset.MinValue) };
        var controller = Build(NewStore(0), updateScheduleStore: updateStore, updateScheduleCache: updateCache);
        await controller.PauseUpdateSchedule(true, CancellationToken.None); await controller.PauseUpdateSchedule(true, CancellationToken.None);
        Assert.Equal(2, updateStore.PauseWriteCount);
    }

    [Fact]
    public async Task PauseUpdateSchedule_UnparseableInput_RejectsWithoutWrite()
    {
        var updateStore = new StubHarvestUpdateScheduleStore(); var updateCache = new StubHarvestUpdateScheduleCache();
        var controller = Build(NewStore(0), updateScheduleStore: updateStore, updateScheduleCache: updateCache);
        controller.ModelState.AddModelError("paused", "invalid"); await controller.PauseUpdateSchedule(false, CancellationToken.None);
        Assert.Empty(updateStore.Saves); Assert.Equal(0, updateCache.ReloadCount);
        Assert.Equal("Invalid update schedule request.", controller.TempData["AdminHarvestBanner"]);
    }

    [Theory]
    [InlineData(nameof(AdminHarvestController.RunNow), "run")]
    [InlineData(nameof(AdminHarvestController.SaveUpdateSchedule), "update-schedule")]
    [InlineData(nameof(AdminHarvestController.PauseUpdateSchedule), "update-pause")]
    public void AdminHarvestStatePosts_RequirePostRouteAndAntiforgery(string methodName, string route)
    {
        var method = typeof(AdminHarvestController).GetMethod(methodName)!;
        Assert.Equal(route, Assert.Single(method.GetCustomAttributes(typeof(HttpPostAttribute), false).Cast<HttpPostAttribute>()).Template);
        Assert.Single(method.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false));
    }

    [Fact]
    public async Task UpdateSchedulePosts_NeverWriteBulkSchedule()
    {
        var bulkStore = new StubHarvestScheduleStore(); var bulkCache = new StubHarvestScheduleCache();
        var controller = Build(NewStore(0), scheduleStore: bulkStore, scheduleCache: bulkCache);
        await controller.SaveUpdateSchedule(30, CancellationToken.None);
        await controller.PauseUpdateSchedule(true, CancellationToken.None);
        Assert.Equal(0, bulkStore.SaveCount); Assert.Equal(0, bulkCache.ReloadCount);
    }

    [Fact]
    public async Task BulkSchedulePosts_NeverWriteUpdateSchedule()
    {
        var updateStore = new StubHarvestUpdateScheduleStore(); var updateCache = new StubHarvestUpdateScheduleCache();
        var controller = Build(NewStore(0), updateScheduleStore: updateStore, updateScheduleCache: updateCache);
        await controller.SaveSchedule(4, CancellationToken.None);
        await controller.PauseSchedule(true, CancellationToken.None);
        Assert.Empty(updateStore.Saves); Assert.Equal(0, updateCache.ReloadCount);
    }

    [Fact]
    public async Task SavingIntervals_DoesNotWritePauseState()
    {
        var bulkStore = new StubHarvestScheduleStore(); var updateStore = new StubHarvestUpdateScheduleStore();
        var controller = Build(NewStore(0), scheduleStore: bulkStore, updateScheduleStore: updateStore);
        await controller.SaveSchedule(4, CancellationToken.None); await controller.SaveUpdateSchedule(30, CancellationToken.None);
        Assert.Equal(0, bulkStore.PauseWriteCount); Assert.Equal(0, updateStore.PauseWriteCount);
    }

    [Fact]
    public async Task HarvestIndex_UpdateScheduleCard_RendersProtectedSaveAndPauseForms()
    {
        var html = await RenderPartialViewAsync("Index", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), false));
        var start = html.IndexOf("id=\"harvest-update-schedule\"", StringComparison.Ordinal);
        var card = html[start..(html.IndexOf("</section>", start, StringComparison.Ordinal) + "</section>".Length)];
        Assert.Contains("Update Schedule", card, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Matches(card, "<form method=\"post\"").Count);
        Assert.Contains("SaveUpdateSchedule", card, StringComparison.Ordinal); Assert.Contains("PauseUpdateSchedule", card, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Matches(card, "name=\"__RequestVerificationToken\"").Count);
        Assert.Contains("id=\"updateIntervalMinutes\" name=\"intervalMinutes\"", card, StringComparison.Ordinal);
        foreach (var interval in new[] { 15, 30, 60, 120 }) Assert.Contains($"value=\"{interval}\"", card, StringComparison.Ordinal);
        Assert.Contains("sample", card, StringComparison.Ordinal); Assert.Contains("research estimate", card, StringComparison.Ordinal);
        Assert.True(html.IndexOf("id=\"harvest-bulk-schedule\"", StringComparison.Ordinal) < start);
        Assert.Contains("Bulk Schedule", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, false, "Off", "Unavailable", "Pause")]
    [InlineData(30, true, "Paused", "Unavailable", "Resume")]
    public async Task HarvestIndex_UpdateScheduleCard_RendersSnapshotState(int? interval, bool paused, string current, string pause, string button)
    {
        var html = await RenderPartialViewAsync("Index", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), false, new(interval, paused, DateTimeOffset.MinValue)));
        var start = html.IndexOf("id=\"harvest-update-schedule\"", StringComparison.Ordinal);
        var card = html[start..(html.IndexOf("</section>", start, StringComparison.Ordinal) + "</section>".Length)];
        var facts = new HtmlParser().ParseDocument(card).QuerySelectorAll("dd");
        Assert.Equal(current, facts[0].TextContent.Trim());
        Assert.Equal(pause, facts[1].TextContent.Trim());
        Assert.Contains($">{button}</button>", card, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Index_ReadsUpdateScheduleSnapshotIntoViewModel()
    {
        var snapshot = new HarvestUpdateScheduleSnapshot(60, true, DateTimeOffset.MinValue);
        var controller = Build(NewStore(0), updateScheduleCache: new StubHarvestUpdateScheduleCache { Current = snapshot });
        var result = Assert.IsType<ViewResult>(await controller.Index());
        Assert.Equal(snapshot, Assert.IsType<AdminHarvestViewModel>(result.Model).UpdateSchedule);
    }

    [Fact]
    public async Task SaveRate_AllowedRate_PersistsAppliesLimiterAndRendersSelected()
    {
        ArchidektThrottle.ResetForTests();
        var path = Path.Combine(Path.GetTempPath(), "DeckFlow.Tests", Guid.NewGuid() + ".db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            var throttle = new HarvestThrottleStore(path);
            var controller = Build(NewStore(0), throttleStore: throttle);
            Assert.IsType<RedirectToActionResult>(await controller.SaveRate(10, CancellationToken.None));
            Assert.Equal(10, (await throttle.GetAsync()).MaxRequestsPerMinute);
            Assert.Equal(10, ArchidektThrottle.CurrentRatePerMinute);
            var model = Assert.IsType<AdminHarvestViewModel>(Assert.IsType<ViewResult>(await controller.Index()).Model);
            Assert.Equal(10, model.RatePerMinute); Assert.Null(model.RateLimitedUtc);
            Assert.Equal("Archidekt rate set to 10 requests per minute.", model.LastBanner);
            var document = await new HtmlParser().ParseDocumentAsync(await RenderPartialViewAsync("Index", model));
            Assert.Equal("10", document.QuerySelector("#harvest-rate-card #ratePerMinute option[selected]")?.GetAttribute("value"));
            Assert.Null(document.QuerySelector("#harvest-rate-limited-banner"));
        }
        finally { ArchidektThrottle.ResetForTests(); DeleteThrottleDatabase(path); }
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(7)]
    [InlineData(15)]
    [InlineData(21)]
    [InlineData(100)]
    public async Task SaveRate_RateOutsideAllowList_RejectedWithoutWrite(int rate)
    {
        ArchidektThrottle.ResetForTests();
        try
        {
            var throttle = new StubHarvestThrottleStore();
            var controller = Build(NewStore(0), throttleStore: throttle);
            Assert.IsType<RedirectToActionResult>(await controller.SaveRate(rate, CancellationToken.None));
            Assert.Equal("Invalid rate.", controller.TempData["AdminHarvestBanner"]);
            Assert.Equal("danger", controller.TempData["AdminHarvestBannerTone"]);
            Assert.Empty(throttle.SavedRates);
            Assert.Equal(ArchidektThrottle.MaxRatePerMinute, ArchidektThrottle.CurrentRatePerMinute);
        }
        finally { ArchidektThrottle.ResetForTests(); }
    }

    [Theory]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(20)]
    public async Task SaveRate_AllowListedRate_SavesThatRate(int rate)
    {
        var throttle = new StubHarvestThrottleStore();
        var controller = Build(NewStore(0), throttleStore: throttle);
        await controller.SaveRate(rate, CancellationToken.None);
        Assert.Equal([rate], throttle.SavedRates); Assert.Equal($"Archidekt rate set to {rate} requests per minute.", controller.TempData["AdminHarvestBanner"]);
    }

    [Fact]
    public void AllowedRatesPerMinute_IsFiveTenTwentyWithinCodeCeiling()
    {
        Assert.Equal([5, 10, 20], AdminHarvestViewModel.AllowedRatesPerMinute); Assert.All(AdminHarvestViewModel.AllowedRatesPerMinute, rate => Assert.InRange(rate, 1, ArchidektThrottle.MaxRatePerMinute));
    }

    [Fact]
    public async Task SaveRate_SameRateTwice_IsIdempotent()
    {
        ArchidektThrottle.ResetForTests(); var path = Path.Combine(Path.GetTempPath(), "DeckFlow.Tests", Guid.NewGuid() + ".db"); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try { var throttle = new HarvestThrottleStore(path); var controller = Build(NewStore(0), throttleStore: throttle); await controller.SaveRate(10, CancellationToken.None); await controller.SaveRate(10, CancellationToken.None); Assert.Equal(10, (await throttle.GetAsync()).MaxRequestsPerMinute); Assert.Equal(10, ArchidektThrottle.CurrentRatePerMinute); }
        finally { ArchidektThrottle.ResetForTests(); DeleteThrottleDatabase(path); }
    }

    [Fact]
    public async Task SaveRate_CrossOrigin_Returns403WithoutWrite()
    {
        ArchidektThrottle.ResetForTests();
        try { var throttle = new StubHarvestThrottleStore(); var controller = Build(NewStore(0), crossOrigin: true, throttleStore: throttle); AssertForbidden(await controller.SaveRate(0, CancellationToken.None)); Assert.Null(controller.TempData["AdminHarvestBanner"]); Assert.Empty(throttle.SavedRates); Assert.Equal(ArchidektThrottle.MaxRatePerMinute, ArchidektThrottle.CurrentRatePerMinute); }
        finally { ArchidektThrottle.ResetForTests(); }
    }

    [Fact]
    public void SaveRate_HasPostRouteAndAntiforgery()
    {
        var method = typeof(AdminHarvestController).GetMethod(nameof(AdminHarvestController.SaveRate))!;
        Assert.Equal("rate", Assert.IsType<HttpPostAttribute>(method.GetCustomAttributes(typeof(HttpPostAttribute), false).Single()).Template); Assert.Single(method.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false));
    }

    [Fact]
    public async Task Index_MapsThrottleSnapshotIntoViewModel()
    {
        var marker = DateTimeOffset.UtcNow; var controller = Build(NewStore(0), throttleStore: new StubHarvestThrottleStore { Snapshot = new HarvestThrottleSnapshot(5, marker, marker) });
        var model = Assert.IsType<AdminHarvestViewModel>(Assert.IsType<ViewResult>(await controller.Index()).Model);
        Assert.Equal(5, model.RatePerMinute); Assert.Equal(marker, model.RateLimitedUtc);
    }

    [Fact]
    public async Task HarvestIndex_RateCard_RendersAllowListFormWithToken()
    {
        var document = await new HtmlParser().ParseDocumentAsync(await RenderPartialViewAsync("Index", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), false) with { RatePerMinute = 20 })); var card = document.QuerySelector("#harvest-rate-card")!;
        Assert.Equal(["5", "10", "20"], card.QuerySelectorAll("option").Select(option => option.GetAttribute("value")!).ToArray()); Assert.Equal("20", card.QuerySelector("option[selected]")?.GetAttribute("value")); Assert.EndsWith("Admin/Harvest/SaveRate", card.QuerySelector("form")?.GetAttribute("action")); Assert.NotNull(card.QuerySelector("input[name=__RequestVerificationToken]")); Assert.Contains("admin-button", card.QuerySelector("button")?.ClassName); Assert.Contains("Code ceiling: 20 requests per minute.", card.TextContent);
    }

    [Fact]
    public async Task ResumeSchedules_Marked_ClearsMarkerUnpausesBothAndReloadsCaches()
    {
        ArchidektThrottle.ResetForTests(); var path = Path.Combine(Path.GetTempPath(), "DeckFlow.Tests", Guid.NewGuid() + ".db"); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            var scheduleStore = new HarvestScheduleStore(path); var updateStore = new HarvestUpdateScheduleStore(path); var throttleStore = new HarvestThrottleStore(path);
            await scheduleStore.EnsureSchemaAsync(); await updateStore.EnsureSchemaAsync(); await throttleStore.EnsureSchemaAsync();
            await scheduleStore.SaveAsync(4, false, DateTimeOffset.UtcNow); await updateStore.SaveAsync(30, false, DateTimeOffset.UtcNow); await throttleStore.MarkRateLimitedAsync(DateTimeOffset.UtcNow);
            var scheduleCache = new HarvestScheduleCache(scheduleStore); var updateCache = new HarvestUpdateScheduleCache(updateStore); await scheduleCache.ReloadAsync(); await updateCache.ReloadAsync();
            var controller = Build(NewStore(0), scheduleStore: scheduleStore, scheduleCache: scheduleCache, updateScheduleStore: updateStore, updateScheduleCache: updateCache, throttleStore: throttleStore);
            Assert.IsType<RedirectToActionResult>(await controller.ResumeSchedules(CancellationToken.None)); Assert.Equal("Rate-limit pause cleared. Both schedules resumed.", controller.TempData["AdminHarvestBanner"]); Assert.Equal("success", controller.TempData["AdminHarvestBannerTone"]);
            Assert.Null((await throttleStore.GetAsync()).RateLimitedUtc); Assert.Equal(new HarvestScheduleSnapshot(4, false, scheduleCache.Snapshot().UpdatedUtc), scheduleCache.Snapshot()); Assert.Equal(new HarvestUpdateScheduleSnapshot(30, false, updateCache.Snapshot().UpdatedUtc), updateCache.Snapshot());
        }
        finally { ArchidektThrottle.ResetForTests(); DeleteThrottleDatabase(path); }
    }

    [Fact]
    public async Task ResumeSchedules_Repeated_SecondCallKeepsManualPause()
    {
        ArchidektThrottle.ResetForTests(); var path = Path.Combine(Path.GetTempPath(), "DeckFlow.Tests", Guid.NewGuid() + ".db"); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            var scheduleStore = new HarvestScheduleStore(path); var updateStore = new HarvestUpdateScheduleStore(path); var throttleStore = new HarvestThrottleStore(path);
            await scheduleStore.EnsureSchemaAsync(); await updateStore.EnsureSchemaAsync(); await throttleStore.EnsureSchemaAsync(); await scheduleStore.SaveAsync(4, false, DateTimeOffset.UtcNow); await updateStore.SaveAsync(30, false, DateTimeOffset.UtcNow); await throttleStore.MarkRateLimitedAsync(DateTimeOffset.UtcNow);
            var scheduleCache = new HarvestScheduleCache(scheduleStore); var updateCache = new HarvestUpdateScheduleCache(updateStore); await scheduleCache.ReloadAsync(); await updateCache.ReloadAsync();
            var controller = Build(NewStore(0), scheduleStore: scheduleStore, scheduleCache: scheduleCache, updateScheduleStore: updateStore, updateScheduleCache: updateCache, throttleStore: throttleStore);
            await controller.ResumeSchedules(CancellationToken.None); await controller.PauseSchedule(true, CancellationToken.None); await controller.ResumeSchedules(CancellationToken.None);
            Assert.Equal("Schedules are not rate-limited; nothing to resume.", controller.TempData["AdminHarvestBanner"]); Assert.True(scheduleCache.Snapshot().Paused); Assert.Null((await throttleStore.GetAsync()).RateLimitedUtc);
        }
        finally { ArchidektThrottle.ResetForTests(); DeleteThrottleDatabase(path); }
    }

    [Fact]
    public async Task ResumeSchedules_StubResumed_ReloadsBothCachesAfterStore()
    {
        var throttle = new StubHarvestThrottleStore { ResumeResult = true }; var bulk = new StubHarvestScheduleCache(); var update = new StubHarvestUpdateScheduleCache(); int[]? counts = null; throttle.OnResume = () => counts = [bulk.ReloadCount, update.ReloadCount];
        await Build(NewStore(0), scheduleCache: bulk, updateScheduleCache: update, throttleStore: throttle).ResumeSchedules(CancellationToken.None);
        Assert.Equal([0, 0], counts!); Assert.Equal(1, throttle.ResumeCalls); Assert.Equal(1, bulk.ReloadCount); Assert.Equal(1, update.ReloadCount);
    }

    [Fact]
    public async Task ResumeSchedules_StubNotMarked_StillReloadsAndReportsNothingToResume()
    {
        var throttle = new StubHarvestThrottleStore(); var bulk = new StubHarvestScheduleCache(); var update = new StubHarvestUpdateScheduleCache(); var controller = Build(NewStore(0), scheduleCache: bulk, updateScheduleCache: update, throttleStore: throttle);
        await controller.ResumeSchedules(CancellationToken.None);
        Assert.Equal("Schedules are not rate-limited; nothing to resume.", controller.TempData["AdminHarvestBanner"]); Assert.Equal(1, bulk.ReloadCount); Assert.Equal(1, update.ReloadCount);
    }

    [Fact]
    public async Task ResumeSchedules_CrossOrigin_Returns403WithoutWrite()
    {
        var throttle = new StubHarvestThrottleStore(); var bulk = new StubHarvestScheduleCache(); var update = new StubHarvestUpdateScheduleCache(); var result = await Build(NewStore(0), crossOrigin: true, scheduleCache: bulk, updateScheduleCache: update, throttleStore: throttle).ResumeSchedules(CancellationToken.None);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result).StatusCode); Assert.Equal(0, throttle.ResumeCalls); Assert.Equal(0, bulk.ReloadCount); Assert.Equal(0, update.ReloadCount);
    }

    [Fact]
    public void ResumeSchedules_HasPostRouteAndAntiforgery()
    {
        var method = typeof(AdminHarvestController).GetMethod(nameof(AdminHarvestController.ResumeSchedules))!;
        Assert.Equal("resume-schedules", Assert.IsType<HttpPostAttribute>(method.GetCustomAttributes(typeof(HttpPostAttribute), false).Single()).Template); Assert.Single(method.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false));
    }

    [Fact]
    public async Task PauseActions_NeverMarkRateLimited()
    {
        var throttle = new StubHarvestThrottleStore(); var controller = Build(NewStore(0), throttleStore: throttle);
        await controller.PauseSchedule(true, CancellationToken.None); await controller.PauseSchedule(false, CancellationToken.None); await controller.PauseUpdateSchedule(true, CancellationToken.None); await controller.PauseUpdateSchedule(false, CancellationToken.None);
        Assert.Equal(0, throttle.MarkCalls); Assert.Equal(0, throttle.ResumeCalls);
    }

    [Fact]
    public async Task HarvestIndex_RateLimited_RendersPersistentBannerWithResumeForm()
    {
        var marker = new DateTimeOffset(2026, 10, 5, 21, 7, 0, TimeSpan.FromHours(2)); var model = CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), false) with { RateLimitedUtc = marker };
        var document = await new HtmlParser().ParseDocumentAsync(await RenderPartialViewAsync("Index", model)); var banner = document.QuerySelector("#harvest-rate-limited-banner")!; var form = banner.QuerySelector("form")!;
        Assert.Contains("admin-banner", banner.ClassName); Assert.Contains("admin-banner--warning", banner.ClassName); Assert.Equal("alert", banner.GetAttribute("role")); Assert.Null(banner.GetAttribute("data-admin-toast")); Assert.Contains("2026-10-05 19:07 UTC", banner.TextContent); Assert.Contains("both schedules were paused", banner.TextContent); Assert.EndsWith("Admin/Harvest/ResumeSchedules", form.GetAttribute("action")); Assert.NotNull(form.QuerySelector("input[name=__RequestVerificationToken]")); Assert.Contains("admin-button", banner.QuerySelector("button")?.ClassName); Assert.Contains("admin-button--secondary", banner.QuerySelector("button")?.ClassName); Assert.Equal("Resume schedules", banner.QuerySelector("button")?.TextContent.Trim()); Assert.Null(banner.ParentElement?.Closest("[role=tabpanel]"));
    }

    [Fact]
    public async Task HarvestIndex_NotRateLimited_OmitsPersistentBanner()
    {
        var document = await new HtmlParser().ParseDocumentAsync(await RenderPartialViewAsync("Index", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), false)));
        Assert.Null(document.QuerySelector("#harvest-rate-limited-banner"));
    }

    [Fact]
    public async Task HarvestIndex_RateLimitedWithOneShotBanner_RendersBothPersistentFirst()
    {
        var model = CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), false) with { RateLimitedUtc = DateTimeOffset.UtcNow, LastBanner = "Schedule updated." };
        var html = await RenderPartialViewAsync("Index", model); Assert.True(html.IndexOf("harvest-rate-limited-banner", StringComparison.Ordinal) < html.IndexOf("Schedule updated.", StringComparison.Ordinal));
    }

    internal static AdminHarvestController Build(ICategoryKnowledgeStore store, bool crossOrigin = false, IArchidektDeckImporter? importer = null, ICommanderCategoryService? commanderCategoryService = null, IHarvestRunStore? runStore = null, IArchidektCacheJobService? jobService = null, IHarvestScheduleStore? scheduleStore = null, IHarvestScheduleCache? scheduleCache = null, IHarvestUpdateScheduleStore? updateScheduleStore = null, IHarvestUpdateScheduleCache? updateScheduleCache = null, IHarvestThrottleStore? throttleStore = null, IHarvestMaintenanceRunner? maintenanceRunner = null, ILogger<AdminHarvestController>? logger = null,
        HarvestAdmissionLock? admission = null, IBoardRoleSummaryMaintenance? rebuild = null,
        IBoardRoleSummaryScheduleStore? boardRoleScheduleStore = null)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Scheme = "https";
        httpContext.Request.Host = new HostString("deckflow.test");
        httpContext.Request.Headers.Origin = crossOrigin ? "https://evil.test" : "https://deckflow.test";

        return new AdminHarvestController(
            jobService ?? new StubArchidektCacheJobService(),
            runStore ?? new StubHarvestRunStore(),
            scheduleStore ?? new StubHarvestScheduleStore(),
            scheduleCache ?? new StubHarvestScheduleCache(),
            updateScheduleStore ?? new StubHarvestUpdateScheduleStore(),
            updateScheduleCache ?? new StubHarvestUpdateScheduleCache(),
            boardRoleScheduleStore ?? new FakeBoardRoleSummaryScheduleStore(DateTimeOffset.UnixEpoch, enabled: false, utcHour: 3),
            throttleStore ?? new StubHarvestThrottleStore(),
            new StubHarvestStatsAggregator(),
            importer ?? new StubArchidektDeckImporter(),
            store,
            commanderCategoryService ?? new CommanderCategoryService(store),
            maintenanceRunner ?? new StubHarvestMaintenanceRunner(),
            new MemoryCache(new MemoryCacheOptions()),
            logger ?? NullLogger<AdminHarvestController>.Instance,
            admission,
            rebuild)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, new StubTempDataProvider()),
        };
    }

    /// <summary>Verifies that the operator can save a valid schedule.</summary>
    [Fact]
    public async Task SaveBoardRoleSummarySchedule_Valid_SavesAndConfirms()
    {
        var scheduleStore = new FakeBoardRoleSummaryScheduleStore(DateTimeOffset.UnixEpoch, enabled: false, utcHour: 3);
        var controller = Build(Preview(), rebuild: new FakeCategoryKnowledgeStore { IsSupported = true },
            boardRoleScheduleStore: scheduleStore);

        AssertRedirect(await controller.SaveBoardRoleSummarySchedule(true, 23, default));

        Assert.Equal((true, 23), Assert.Single(scheduleStore.Saves));
        Assert.Equal("Board-role rebuild schedule updated.", Banner(controller));
    }

    /// <summary>Verifies that missing and out-of-range hours leave the schedule unchanged.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(24)]
    [InlineData(null)]
    public async Task SaveBoardRoleSummarySchedule_InvalidHour_ShowsErrorWithoutWrite(int? utcHour)
    {
        var scheduleStore = new FakeBoardRoleSummaryScheduleStore(DateTimeOffset.UnixEpoch, enabled: false, utcHour: 3);
        var controller = Build(Preview(), rebuild: new FakeCategoryKnowledgeStore { IsSupported = true },
            boardRoleScheduleStore: scheduleStore);

        AssertRedirect(await controller.SaveBoardRoleSummarySchedule(true, utcHour, default));

        Assert.Empty(scheduleStore.Saves);
        Assert.StartsWith("Invalid board-role rebuild hour.", Banner(controller));
    }

    /// <summary>Verifies that a cross-origin request leaves the schedule unchanged.</summary>
    [Fact]
    public async Task SaveBoardRoleSummarySchedule_CrossOrigin_RefusesWithoutWrite()
    {
        var scheduleStore = new FakeBoardRoleSummaryScheduleStore(DateTimeOffset.UnixEpoch, enabled: false, utcHour: 3);
        var controller = Build(Preview(), crossOrigin: true, rebuild: new FakeCategoryKnowledgeStore { IsSupported = true },
            boardRoleScheduleStore: scheduleStore);

        AssertForbidden(await controller.SaveBoardRoleSummarySchedule(true, 3, default));

        Assert.Empty(scheduleStore.Saves);
    }

    /// <summary>Verifies that an unsupported provider refuses the request.</summary>
    [Fact]
    public async Task SaveBoardRoleSummarySchedule_Unsupported_RefusesWithoutWrite()
    {
        var scheduleStore = new FakeBoardRoleSummaryScheduleStore(DateTimeOffset.UnixEpoch, enabled: false, utcHour: 3);
        var controller = Build(Preview(), rebuild: new FakeCategoryKnowledgeStore(), boardRoleScheduleStore: scheduleStore);

        AssertRedirect(await controller.SaveBoardRoleSummarySchedule(true, 3, default));

        Assert.Empty(scheduleStore.Saves);
        Assert.Equal("Board-role summary rebuild requires PostgreSQL.", Banner(controller));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Index_BoardRoleSummarySchedule_UsesRecentSuccessOrFallsBackToOlderHistory(bool needsFallback)
    {
        var now = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        var snapshot = new BoardRoleSummaryScheduleSnapshot(true, 3, now, now);
        var olderSuccess = now.UtcDateTime.AddDays(-1);
        var recentSuccess = now.UtcDateTime.AddHours(-1);
        var builds = Enumerable.Range(0, 10).Select(index => new BoardRoleSummaryBuildRecord
        {
            Status = !needsFallback && index == 1 ? BoardRoleSummaryBuildStatus.Succeeded : BoardRoleSummaryBuildStatus.Failed,
            EndedUtc = now.UtcDateTime.AddHours(-index),
        }).ToArray();
        var rebuild = new FakeCategoryKnowledgeStore
        {
            IsSupported = true,
            RecentBuilds = builds,
            LatestSucceededEndUtc = olderSuccess,
        };
        var controller = Build(Preview(), rebuild: rebuild,
            boardRoleScheduleStore: new FakeBoardRoleSummaryScheduleStore(snapshot));

        var model = Assert.IsType<AdminHarvestViewModel>(Assert.IsType<ViewResult>(await controller.Index()).Model);

        Assert.Equal(0, rebuild.LatestNonRejectedBuildCalls);
        Assert.Equal(snapshot, model.BoardRoleSummarySchedule);
        Assert.Equal(needsFallback ? olderSuccess : recentSuccess, model.LastSuccessfulBoardRoleSummaryRebuildUtc);
        Assert.Equal(builds, model.RecentBoardRoleSummaryBuilds.ToArray());
    }

    [Fact]
    public async Task Index_BoardRoleSummarySchedule_ReadFailureRendersUnavailable()
    {
        var controller = Build(Preview(), rebuild: new FakeCategoryKnowledgeStore { IsSupported = true, RecentBuilds = [] },
            boardRoleScheduleStore: new FakeBoardRoleSummaryScheduleStore(DateTimeOffset.UnixEpoch, enabled: false, utcHour: 3) { FailFirstRead = true });

        var model = Assert.IsType<AdminHarvestViewModel>(Assert.IsType<ViewResult>(await controller.Index()).Model);
        Assert.True(model.SupportsBoardRoleSummaryRebuild);
        Assert.Null(model.BoardRoleSummarySchedule);

        var document = await new HtmlParser().ParseDocumentAsync(await RenderPartialViewAsync("Index", model));
        var card = document.QuerySelector("#board-role-rebuild-schedule")!;
        Assert.Equal(new[] { "Unavailable", "—", "Unavailable" },
            card.QuerySelectorAll("dd").Select(value => value.TextContent.Trim()));
        Assert.Null(card.QuerySelector("form"));
    }

    [Theory]
    [InlineData(BoardRoleSummaryBuildStatus.Rejected, true)]
    [InlineData(BoardRoleSummaryBuildStatus.Failed, true)]
    [InlineData(BoardRoleSummaryBuildStatus.Succeeded, false)]
    public async Task Index_BoardRoleSummarySchedule_ReportsErrorFromLastActualRebuild(
        BoardRoleSummaryBuildStatus newestStatus, bool showsError)
    {
        var rebuild = new FakeCategoryKnowledgeStore
        {
            IsSupported = true,
            RecentBuilds =
            [
                new() { Status = newestStatus, ErrorText = newestStatus == BoardRoleSummaryBuildStatus.Failed ? "Rebuild error" : "Wrong row" },
                new() { Status = BoardRoleSummaryBuildStatus.Failed, ErrorText = newestStatus == BoardRoleSummaryBuildStatus.Failed ? "Wrong row" : "Rebuild error" },
            ],
        };

        var controller = Build(Preview(), rebuild: rebuild);
        var model = Assert.IsType<AdminHarvestViewModel>(Assert.IsType<ViewResult>(await controller.Index()).Model);

        var document = await new HtmlParser().ParseDocumentAsync(await RenderPartialViewAsync("Index", model));
        var card = document.QuerySelector("#board-role-rebuild-schedule")!;
        var errorLabel = card.QuerySelectorAll("dt").SingleOrDefault(label => label.TextContent.Trim() == "Last rebuild error");
        if (showsError)
        {
            Assert.NotNull(errorLabel);
            Assert.Equal("Rebuild error", errorLabel.NextElementSibling?.TextContent.Trim());
        }
        else
        {
            Assert.Null(errorLabel);
            Assert.DoesNotContain("Rebuild error", card.TextContent);
        }
    }

    [Theory]
    [InlineData(BoardRoleSummaryBuildStatus.Failed, true)]
    [InlineData(BoardRoleSummaryBuildStatus.Succeeded, false)]
    [InlineData(BoardRoleSummaryBuildStatus.Cancelled, false)]
    public async Task Index_BoardRoleSummarySchedule_FallsBackAfterTenRefusals(
        BoardRoleSummaryBuildStatus olderStatus, bool showsError)
    {
        var rebuild = new FakeCategoryKnowledgeStore
        {
            IsSupported = true,
            RecentBuilds =
            [
                .. Enumerable.Repeat(new BoardRoleSummaryBuildRecord { Status = BoardRoleSummaryBuildStatus.Rejected }, 10),
                new() { Status = olderStatus, ErrorText = showsError ? "Older rebuild error" : null },
                new() { Status = BoardRoleSummaryBuildStatus.Failed, ErrorText = "Earlier failure" },
            ],
        };
        var controller = Build(Preview(), rebuild: rebuild);

        var model = Assert.IsType<AdminHarvestViewModel>(Assert.IsType<ViewResult>(await controller.Index()).Model);
        Assert.Equal(1, rebuild.LatestNonRejectedBuildCalls);
        Assert.Equal(10, model.RecentBoardRoleSummaryBuilds.Count);
        Assert.All(model.RecentBoardRoleSummaryBuilds, build => Assert.Equal(BoardRoleSummaryBuildStatus.Rejected, build.Status));

        var document = await new HtmlParser().ParseDocumentAsync(await RenderPartialViewAsync("Index", model));
        var card = document.QuerySelector("#board-role-rebuild-schedule")!;
        var errorLabel = card.QuerySelectorAll("dt").SingleOrDefault(label => label.TextContent.Trim() == "Last rebuild error");
        Assert.Equal(showsError ? "Older rebuild error" : null, errorLabel?.NextElementSibling?.TextContent.Trim());
        Assert.Equal(showsError, errorLabel is not null);
    }

    /// <summary>Verifies the schedule card by provider and enabled state.</summary>
    [Theory]
    [InlineData(true, true, "On", "2026-12-21 03:00")]
    [InlineData(true, false, "Off", "Off")]
    [InlineData(false, false, "", "")]
    public async Task Index_BoardRoleSummarySchedule_RendersStatusAndControls(
        bool supported, bool enabled, string status, string nextRun)
    {
        var now = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        var failedBuild = new BoardRoleSummaryBuildRecord { Status = BoardRoleSummaryBuildStatus.Failed, ErrorText = "Rebuild error", EndedUtc = now.UtcDateTime };
        var model = CreateHarvestViewModel([], false) with
        {
            MaintenanceAsOfUtc = now,
            SupportsBoardRoleSummaryRebuild = supported,
            BoardRoleSummarySchedule = supported ? new(enabled, 3, null, now) : null,
            LastSuccessfulBoardRoleSummaryRebuildUtc = now.UtcDateTime.AddHours(-1),
            RecentBoardRoleSummaryBuilds =
            [
                failedBuild
            ],
            LastFailedBoardRoleSummaryRebuild = failedBuild,
        };
        var document = await new HtmlParser().ParseDocumentAsync(await RenderPartialViewAsync("Index", model));
        var card = document.QuerySelector("#board-role-rebuild-schedule")!;
        Assert.Contains("Board-role rebuild schedule", card.TextContent);

        if (!supported)
        {
            Assert.Contains("Board-role summary rebuild requires PostgreSQL.", card.TextContent);
            Assert.Null(card.QuerySelector("form"));
            return;
        }

        Assert.Equal(new[] { status, "2026-12-20 11:00", nextRun, "Rebuild error" },
            card.QuerySelectorAll("dd").Select(value => value.TextContent.Trim()));
        Assert.Equal(enabled, card.QuerySelector(".admin-maintenance__actions > label > input[name=enabled]")!.HasAttribute("checked"));
        Assert.Equal("3", card.QuerySelector("option[selected]")!.GetAttribute("value"));
        var choices = card.QuerySelectorAll("select[name=utcHour] option");
        Assert.Equal(24, choices.Length);
        Assert.Equal("00:00", choices[0].TextContent);
        Assert.Equal("23:00", choices[23].TextContent);
        Assert.NotNull(card.QuerySelector("button[type=submit]"));
    }

    [Fact]
    public async Task BoardRoleSummaryRebuild_SqliteIndexAndPostAreGuarded()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var sqlite = DeckFlow.Core.Storage.RelationalDatabaseConnection.FromSqlitePath(
            Path.Combine(Path.GetTempPath(), $"deckflow-summary-{Guid.NewGuid():N}.db"));
        var store = new CategoryKnowledgeStore(Path.GetTempPath(), cache, connectionInfo: sqlite);
        var rebuild = new FakeCategoryKnowledgeStore { IsSupported = store.IsSupported };
        var runner = new StubHarvestMaintenanceRunner();
        var controller = Build(Preview(), maintenanceRunner: runner, rebuild: rebuild);

        var page = Assert.IsType<ViewResult>(await controller.Index());
        var model = Assert.IsType<AdminHarvestViewModel>(page.Model);
        Assert.False(model.SupportsBoardRoleSummaryRebuild);
        Assert.Empty(model.RecentBoardRoleSummaryBuilds);
        Assert.Equal(0, rebuild.RebuildHistoryCalls);
        AssertRedirect(await controller.MaintenanceRebuildBoardRoleSummary(true));
        Assert.Equal("Board-role summary rebuild requires PostgreSQL.", Banner(controller));
        Assert.Empty(runner.Started);
    }

    [Fact]
    public async Task MaintenanceBackfill_Confirmed_StartsBackfill()
    {
        var store = Preview();
        var runner = new StubHarvestMaintenanceRunner();
        var controller = Build(store, maintenanceRunner: runner);
        AssertRedirect(await controller.MaintenanceBackfill(true));
        Assert.Equal([HarvestMaintenanceOperation.Backfill], runner.Started);
        Assert.StartsWith("Marker backfill started", Banner(controller));
        Assert.Equal(0, store.MaintenancePreviewCalls);
    }

    [Fact]
    public async Task MaintenanceBackfill_NotConfirmed_DoesNotStart()
    {
        var logger = new CapturingLogger<AdminHarvestController>();
        var runner = new StubHarvestMaintenanceRunner();
        var controller = Build(Preview(), maintenanceRunner: runner, logger: logger);
        AssertRedirect(await controller.MaintenanceBackfill(false));
        Assert.Empty(runner.Started);
        Assert.Equal("Tick the confirmation box to start Marker backfill.", Banner(controller));
        AssertRefusal(logger, HarvestMaintenanceOperation.Backfill, "not_confirmed");
    }

    [Fact]
    public void MaintenanceBackfill_IsPostWithAntiforgery()
    {
        var method = typeof(AdminHarvestController).GetMethod("MaintenanceBackfill")!;
        Assert.Contains(method.GetCustomAttributes(typeof(HttpPostAttribute), false), attribute => ((HttpPostAttribute)attribute).Template == "maintenance/backfill");
        Assert.Single(method.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false));
    }

    [Fact]
    public async Task MaintenanceBackfill_CrossOrigin_Returns403()
    {
        var runner = new StubHarvestMaintenanceRunner();
        AssertForbidden(await Build(Preview(), crossOrigin: true, maintenanceRunner: runner).MaintenanceBackfill(true));
        Assert.Empty(runner.Started);
    }

    [Fact]
    public async Task MaintenancePreview_MarkerBackfillPending_ShowsBackfillBanner()
    {
        var store = Preview();
        store.MaintenancePreview = new HarvestMaintenancePreview(0, 0, 0) { MarkerBackfillPending = true };
        var controller = Build(store);
        AssertRedirect(await controller.MaintenancePreview(default));
        Assert.Equal("Maintenance counts wait for the marker backfill. Run Marker backfill first.", Banner(controller));
    }

    [Fact]
    public async Task IndexView_Idle_RendersPreviewRowThenBackfillFirst()
    {
        var html = await RenderPartialViewAsync("Index", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), false) with { Maintenance = HarvestMaintenanceStatus.Idle });
        var backfill = html.IndexOf("data-maintenance-operation=\"backfill\"", StringComparison.Ordinal);
        var preview = html.IndexOf("data-maintenance-operation=\"preview\"", StringComparison.Ordinal);
        var purge = html.IndexOf("data-maintenance-operation=\"purge\"", StringComparison.Ordinal);
        Assert.True(preview >= 0 && preview < backfill && backfill < purge);
        Assert.Contains("name=\"confirmed\"", html[backfill..html.IndexOf("</form>", backfill, StringComparison.Ordinal)]);
    }

    [Fact]
    public async Task MaintenanceStart_NotRecorded_ShowsDangerBanner()
    {
        var runner = new StubHarvestMaintenanceRunner { TryStartResult = HarvestMaintenanceStartResult.NotRecorded };
        var controller = Build(Preview(0, 0, 0), maintenanceRunner: runner);
        AssertRedirect(await controller.MaintenanceBackfill(true));
        Assert.Empty(runner.Started);
        Assert.Equal("Marker backfill was not started: its run record could not be saved. Nothing was changed; see the logs.", Banner(controller));
    }

    private sealed class StubHarvestMaintenanceRunner : IHarvestMaintenanceRunner
    {
        public List<HarvestMaintenanceOperation> Started { get; } = [];
        public HarvestMaintenanceStatus Status { get; set; } = HarvestMaintenanceStatus.Idle;
        public HarvestMaintenanceStartResult TryStartResult { get; set; } = HarvestMaintenanceStartResult.Started;
        public int RequestStopCalls { get; private set; }
        public Task<HarvestMaintenanceStartResult> TryStartAsync(HarvestMaintenanceOperation operation, CancellationToken cancellationToken = default) { if (TryStartResult == HarvestMaintenanceStartResult.Started) Started.Add(operation); return Task.FromResult(TryStartResult); }
        public bool RequestStop() { RequestStopCalls++; return Status.IsRunning; }
        public HarvestMaintenanceStatus GetStatus() => Status;
        public Task<HarvestMaintenanceStatus> GetStatusAsync(CancellationToken cancellationToken = default) => Task.FromResult(Status);
    }

    private static FakeCategoryKnowledgeStore Preview(int? retentionExcess = 0, int purgeCandidates = 0, int refetchCandidates = 0, int queued = 0)
        => new(0) { MaintenancePreview = retentionExcess.HasValue ? new HarvestMaintenancePreview(retentionExcess.Value, purgeCandidates, refetchCandidates) with { QueuedForRefetch = queued } : null };

    internal static string Banner(AdminHarvestController controller)
        => Assert.IsType<string>(controller.TempData["AdminHarvestBanner"]);

    private static void AssertRedirect(IActionResult result)
        => Assert.Equal(nameof(AdminHarvestController.Index), Assert.IsType<RedirectToActionResult>(result).ActionName);

    private static void AssertRefusal(CapturingLogger<AdminHarvestController> logger, HarvestMaintenanceOperation operation, string reason)
        => Assert.Contains(logger.Entries, entry => entry.Any(pair => pair.Key == "Operation" && Equals(pair.Value, operation)) && entry.Any(pair => pair.Key == "Reason" && Equals(pair.Value, reason)));

    private static List<DeckEntry> IllegalEntries(string reason)
    {
        if (reason == "no_commander")
        {
            return new List<DeckEntry>
            {
                new DeckEntry { Name = "Sol Ring", NormalizedName = "Sol Ring", Category = "Ramp", Quantity = 1, Board = "mainboard" },
                new DeckEntry { Name = "Wastes", NormalizedName = "wastes", Quantity = 99, Board = "mainboard" },
            };
        }

        if (reason == "wrong_size")
        {
            return new List<DeckEntry>
            {
                new DeckEntry { Name = "Sol Ring", NormalizedName = "Sol Ring", Category = "Ramp", Quantity = 1, Board = "mainboard" },
                new DeckEntry { Name = LegalCommanderDeck.CommanderName, NormalizedName = "test commander", Quantity = 1, Board = "commander" },
                new DeckEntry { Name = "Wastes", NormalizedName = "wastes", Quantity = 97, Board = "mainboard" },
            };
        }

        var entries = LegalCommanderDeck.Complete(new[]
        {
            new DeckEntry { Name = "Sol Ring", NormalizedName = "Sol Ring", Category = "Ramp", Quantity = 1, Board = "mainboard" },
        });
        return entries;
    }

    private sealed class StubHarvestThrottleStore : IHarvestThrottleStore
    {
        public HarvestThrottleSnapshot Snapshot { get; set; } = new(20, null, DateTimeOffset.MinValue);
        public List<int> SavedRates { get; } = [];
        public bool ResumeResult { get; set; }
        public int ResumeCalls { get; private set; }
        public int MarkCalls { get; private set; }
        public Action? OnResume { get; set; }
        public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<HarvestThrottleSnapshot> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(Snapshot);
        public Task SaveRateAsync(int ratePerMinute, DateTimeOffset now, CancellationToken cancellationToken = default) { SavedRates.Add(ratePerMinute); Snapshot = Snapshot with { MaxRequestsPerMinute = ratePerMinute, UpdatedUtc = now }; return Task.CompletedTask; }
        public Task MarkRateLimitedAsync(DateTimeOffset now, CancellationToken cancellationToken = default) { MarkCalls++; return Task.CompletedTask; }
        public Task<bool> ResumeAfterRateLimitAsync(DateTimeOffset now, CancellationToken cancellationToken = default) { ResumeCalls++; OnResume?.Invoke(); return Task.FromResult(ResumeResult); }
    }

    private static void DeleteThrottleDatabase(string path)
    {
        if (!File.Exists(path)) return;
        SqliteConnection.ClearPool(new SqliteConnection($"Data Source={Path.GetFullPath(path)}"));
        GC.Collect(); GC.WaitForPendingFinalizers(); File.Delete(path);
    }

    [Fact]
    public async Task HarvestHealthStrip_RendersValuesAndUnknownDatabaseSize()
    {
        var known = new HarvestStatsPayload(1234, 0, 56, 78, 0, Array.Empty<HarvestRunRow>(), 2048, null, null, null, null, new HarvestHealthSignals(HarvestBacklogReason.None, 100, 3, 0, false));
        var unknown = known with { DatabaseSizeBytes = null };

        var knownHtml = await RenderPartialViewAsync("_HarvestHealthStrip", known);
        var unknownHtml = await RenderPartialViewAsync("_HarvestHealthStrip", unknown);

        Assert.Contains("health-processed-decks", knownHtml, StringComparison.Ordinal);
        Assert.Contains("1,234", knownHtml, StringComparison.Ordinal);
        Assert.Contains("health-queued-decks", knownHtml, StringComparison.Ordinal);
        Assert.Contains("56", knownHtml, StringComparison.Ordinal);
        Assert.Contains("health-distinct-commanders", knownHtml, StringComparison.Ordinal);
        Assert.Contains("78", knownHtml, StringComparison.Ordinal);
        Assert.Contains("health-database-size", knownHtml, StringComparison.Ordinal);
        Assert.Contains("2 KB", knownHtml, StringComparison.Ordinal);
        Assert.Contains("&#x2014;", unknownHtml, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HarvestBacklogReason.AboveFloor, "Backlog exceeds floor", "configured floor 100")]
    [InlineData(HarvestBacklogReason.Growing, "Backlog growing", "3 consecutive runs")]
    [InlineData(HarvestBacklogReason.AboveFloorAndGrowing, "Backlog exceeds floor and growing", "grew for 3 consecutive runs")]
    public async Task HarvestHealthStrip_FlaggedReason_RendersReasonAndThreshold(
        HarvestBacklogReason reason,
        string expectedText,
        string expectedTitle)
    {
        var payload = new HarvestStatsPayload(0, 0, 0, 0, 0, Array.Empty<HarvestRunRow>(), null, null, null, null, null, new HarvestHealthSignals(reason, 100, 3, 0, false));

        var html = await RenderPartialViewAsync("_HarvestHealthStrip", payload);

        Assert.Contains("health-backlog-flag", html, StringComparison.Ordinal);
        Assert.Contains(expectedText, html, StringComparison.Ordinal);
        Assert.Contains(expectedTitle, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HarvestHealthStrip_NoneReason_DoesNotRenderBacklogBadge()
    {
        var payload = new HarvestStatsPayload(0, 0, 0, 0, 0, Array.Empty<HarvestRunRow>(), null, null, null, null, null, new HarvestHealthSignals(HarvestBacklogReason.None, 100, 3, 0, false));

        var html = await RenderPartialViewAsync("_HarvestHealthStrip", payload);

        Assert.DoesNotContain("health-backlog-flag", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, false, 3, "Discovering new decks", false)]
    [InlineData(2, false, 3, "Zero-discovery streak: 2", false)]
    [InlineData(3, true, 3, "Zero-discovery streak: 3&#x2B;", true)]
    [InlineData(2, false, 2, "Zero-discovery streak: 2", true)]
    public async Task HarvestZeroDiscovery_RendersExpectedStreakState(
        int streak,
        bool capped,
        int threshold,
        string expectedText,
        bool expectsWarning)
    {
        var signals = new HarvestHealthSignals(HarvestBacklogReason.None, 100, threshold, streak, capped);

        var html = await RenderPartialViewAsync("_HarvestZeroDiscovery", signals);

        Assert.Contains("harvest-zero-discovery", html, StringComparison.Ordinal);
        Assert.Contains(expectsWarning ? "Zero-discovery streak:" : expectedText, html, StringComparison.Ordinal);
        Assert.Equal(expectsWarning, html.Contains("admin-badge--warning", StringComparison.Ordinal));
        if (expectsWarning)
        {
            var badgeContent = Regex.Escape(streak.ToString(CultureInfo.InvariantCulture))
                + (capped ? Regex.Escape("&#x2B;") : string.Empty);
            Assert.Matches(@"admin-badge--alert\"">\s*" + badgeContent + @"\s*</span>", html);
        }
    }

    private static async Task<string> RenderPartialViewAsync(string viewName, object model)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ObjectPoolProvider, DefaultObjectPoolProvider>();
        services.AddSingleton<DiagnosticListener>(_ => new DiagnosticListener("DeckFlow.Web.Tests"));
        services.AddSingleton<DiagnosticSource>(serviceProvider => serviceProvider.GetRequiredService<DiagnosticListener>());
        services.AddSingleton<IWebHostEnvironment>(CreateHostingEnvironment());
        services.AddSingleton<IHostEnvironment>(serviceProvider => serviceProvider.GetRequiredService<IWebHostEnvironment>());
        services.AddLogging();
        services.AddControllersWithViews().AddApplicationPart(typeof(AdminHarvestController).Assembly);

        using var serviceProvider = services.BuildServiceProvider();
        var httpContext = new DefaultHttpContext
        {
            RequestServices = serviceProvider,
        };

        var routeData = new RouteData(new RouteValueDictionary(new Dictionary<string, object?> { ["controller"] = "AdminHarvest" }));
        routeData.Routers.Add(new TestRouter());
        var actionContext = new ActionContext(httpContext, routeData, new ActionDescriptor());
        var viewEngine = serviceProvider.GetRequiredService<IRazorViewEngine>();
        var viewResult = viewEngine.FindView(actionContext, viewName, isMainPage: false);
        Assert.True(viewResult.Success, $"View '{viewName}' was not found. Searched: {string.Join(", ", viewResult.SearchedLocations ?? Array.Empty<string>())}");

        var viewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary())
        {
            Model = model,
        };

        await using var writer = new StringWriter();
        var viewContext = new ViewContext(
            actionContext,
            viewResult.View!,
            viewData,
            new TempDataDictionary(httpContext, new StubTempDataProvider()),
            writer,
            new HtmlHelperOptions());

        await viewResult.View!.RenderAsync(viewContext);
        return writer.ToString();
    }

    private static IWebHostEnvironment CreateHostingEnvironment()
    {
        var contentRoot = AppContext.BaseDirectory;
        var fileProvider = new NullFileProvider();
        return new TestWebHostEnvironment
        {
            ApplicationName = typeof(AdminHarvestController).Assembly.GetName().Name ?? "DeckFlow.Web",
            ContentRootPath = contentRoot,
            ContentRootFileProvider = fileProvider,
            EnvironmentName = Environments.Development,
            WebRootPath = contentRoot,
            WebRootFileProvider = fileProvider,
        };
    }

    private sealed class TestRouter : IRouter
    {
        public VirtualPathData? GetVirtualPath(VirtualPathContext context)
        {
            var action = context.Values["action"]?.ToString();
            return action is null ? null : new VirtualPathData(this, $"Admin/Harvest/{action}");
        }

        public Task RouteAsync(RouteContext context) => Task.CompletedTask;
    }

    private sealed class StubArchidektCacheJobService : IArchidektCacheJobService
    {
        public List<(HarvestRunKind Kind, TimeSpan Duration, HarvestTriggerSource Trigger)> Requests { get; } = [];

        public bool StartedNewJob { get; set; } = true;

        public Task<ArchidektCacheJobEnqueueResult> EnqueueAsync(HarvestRunKind kind, TimeSpan duration, HarvestTriggerSource trigger, CancellationToken cancellationToken = default)
        {
            Requests.Add((kind, duration, trigger));
            var job = new ArchidektCacheJobStatus(Guid.NewGuid(), ArchidektCacheJobState.Queued, (int)duration.TotalSeconds, DateTimeOffset.UtcNow, null, null, 0, 0, null);
            return Task.FromResult(new ArchidektCacheJobEnqueueResult(job, StartedNewJob));
        }

        public Task<bool> CancelActiveAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(false);
    }

    private sealed class StubHarvestRunStore : IHarvestRunStore
    {
        public List<(HarvestRunKind Kind, HarvestTriggerSource? TriggerSource)> Inserted { get; } = [];

        public List<(HarvestRunState State, string? ErrorMessage)> StateUpdates { get; } = [];

        public Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<Guid> InsertQueuedAsync(HarvestRunKind kind, int durationSeconds, string? url, DateTimeOffset now, HarvestTriggerSource? triggerSource, CancellationToken cancellationToken = default)
        {
            Inserted.Add((kind, triggerSource));
            return Task.FromResult(Guid.NewGuid());
        }

        public Task UpdateStateAsync(Guid id, HarvestRunState state, DateTimeOffset? startedUtc, DateTimeOffset? completedUtc, int? decksProcessed, int? additionalDecksFound, string? errorMessage, CancellationToken cancellationToken = default)
        {
            StateUpdates.Add((state, errorMessage));
            return Task.CompletedTask;
        }

        public Task UpdateProgressAsync(Guid id, int decksProcessed, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task SetSweepCountsAsync(Guid id, int decksEnqueued, int decksDrained, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task SetUpdateCountsAsync(Guid id, int pagesPolled, int refreshesRequeued, int refreshesDrained, int newIdsSeen, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<HarvestRunRow?> GetActiveAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<HarvestRunRow?>(null);

        public Task<HarvestRunRow?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult<HarvestRunRow?>(null);

        public Task<IReadOnlyList<HarvestRunRow>> GetRecentAsync(int n, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<HarvestRunRow>>(Array.Empty<HarvestRunRow>());

        public Task<IReadOnlyList<HarvestRunRow>> GetRecentHealthSignalRunsAsync(int n, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<HarvestRunRow>>(Array.Empty<HarvestRunRow>());

        public Task<string> GetRecentRevisionAsync(CancellationToken cancellationToken = default)
            => Task.FromResult("0");

        public Task<HarvestFailureStreak> GetFailureStreakSinceLastSuccessAsync(HarvestRunKind kind, CancellationToken cancellationToken = default)
            => Task.FromResult(new HarvestFailureStreak(0, null, null));

        public Task<DateTimeOffset?> GetLastScheduledSuccessUtcAsync(HarvestRunKind kind, CancellationToken cancellationToken = default)
            => Task.FromResult<DateTimeOffset?>(null);

        public Task<long> GetTotalSucceededCountAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(0L);
    }

    private sealed class StubHarvestScheduleStore : IHarvestScheduleStore
    {
        public int SaveCount { get; private set; }
        public int PauseWriteCount { get; private set; }

        public Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<HarvestScheduleSnapshot> GetAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(DefaultSchedule);

        public Task SaveAsync(int? intervalHours, bool paused, DateTimeOffset now, CancellationToken cancellationToken = default)
        {
            SaveCount++;
            return Task.CompletedTask;
        }
        public Task SaveIntervalAsync(int? intervalHours, DateTimeOffset now, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetPausedAsync(bool paused, DateTimeOffset now, CancellationToken cancellationToken = default) { PauseWriteCount++; return Task.CompletedTask; }
    }

    private sealed class StubHarvestScheduleCache : IHarvestScheduleCache
    {
        public int ReloadCount { get; private set; }

        public HarvestScheduleSnapshot Snapshot() => DefaultSchedule;

        public Task ReloadAsync(CancellationToken cancellationToken = default)
        {
            ReloadCount++;
            return Task.CompletedTask;
        }
        public void ForcePausedSnapshot() { /* Why: these tests never drive a rate-limit trip. */ }
    }

    private sealed class StubHarvestUpdateScheduleStore : IHarvestUpdateScheduleStore
    {
        public List<(int? IntervalMinutes, bool Paused)> Saves { get; } = new();
        public int PauseWriteCount { get; private set; }

        public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<HarvestUpdateScheduleSnapshot> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(DefaultUpdateSchedule);
        public Task SaveAsync(int? intervalMinutes, bool paused, DateTimeOffset now, CancellationToken cancellationToken = default)
        {
            Saves.Add((intervalMinutes, paused));
            return Task.CompletedTask;
        }
        public Task SaveIntervalAsync(int? intervalMinutes, DateTimeOffset now, CancellationToken cancellationToken = default)
        {
            Saves.Add((intervalMinutes, false));
            return Task.CompletedTask;
        }
        public Task SetPausedAsync(bool paused, DateTimeOffset now, CancellationToken cancellationToken = default) { PauseWriteCount++; return Task.CompletedTask; }
    }

    private sealed class StubHarvestUpdateScheduleCache : IHarvestUpdateScheduleCache
    {
        public HarvestUpdateScheduleSnapshot Current { get; set; } = DefaultUpdateSchedule;
        public int ReloadCount { get; private set; }
        public HarvestUpdateScheduleSnapshot Snapshot() => Current;
        public Task ReloadAsync(CancellationToken cancellationToken = default)
        {
            ReloadCount++;
            return Task.CompletedTask;
        }
        public void ForcePausedSnapshot() { /* Why: these tests never drive a rate-limit trip. */ }
    }

    private sealed class StubHarvestStatsAggregator : IHarvestStatsAggregator
    {
        public Task<HarvestStatsPayload> GetAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new HarvestStatsPayload(
                0,
                0,
                0,
                0,
                0,
                Array.Empty<HarvestRunRow>(),
                null,
                null,
                null,
                null,
                null,
                new HarvestHealthSignals(HarvestBacklogReason.None, 100, 3, 0, false)));

        public void Invalidate()
        {
        }
    }

    private sealed class StubArchidektDeckImporter : IArchidektDeckImporter
    {
        public List<DeckEntry> Entries { get; set; } = LegalCommanderDeck.Complete(Array.Empty<DeckEntry>());

        public ArchidektDeckMetadata? Metadata { get; set; } = LegalCommanderDeck.Metadata();

        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => Task.FromResult(Entries);

        public async Task<ArchidektDeckImportResult> ImportWithMetadataAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => new(await ImportAsync(urlOrDeckId, cancellationToken), Metadata);
    }

    [Fact]
    public async Task CommanderCategories_SameOrigin_ReturnsTypedPartial()
    {
        var result = await Build(NewStore(0)).CommanderCategories("Krenko, Mob Boss");
        var view = Assert.IsType<PartialViewResult>(result);
        var model = Assert.IsType<CommanderCategoryBreakdownViewModel>(view.Model);
        Assert.Equal("_CommanderCategoryBreakdown", view.ViewName);
        Assert.Equal("Krenko, Mob Boss", model.CommanderName);
    }

    [Fact]
    public async Task CommanderCategories_CrossOrigin_Returns403WithoutLookup()
    {
        var service = new CountingCommanderCategoryService();
        var result = await Build(NewStore(0), crossOrigin: true, commanderCategoryService: service).CommanderCategories("Krenko");
        AssertForbidden(result);
        Assert.Equal(0, service.CallCount);
    }

    [Fact]
    public async Task CommanderCategories_SkipsProcessedDeckCount()
    {
        var service = new CountingCommanderCategoryService();
        await Build(NewStore(0), commanderCategoryService: service).CommanderCategories("Krenko");
        Assert.False(service.IncludeProcessedDeckCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CommanderCategories_BlankName_Returns400WithoutLookup(string? name)
    {
        var service = new CountingCommanderCategoryService();
        var result = await Build(NewStore(0), commanderCategoryService: service).CommanderCategories(name);
        Assert.IsAssignableFrom<BadRequestResult>(result);
        Assert.Equal(0, service.CallCount);
    }

    [Fact]
    public async Task CommanderCategories_UsesExistingAggregationFiltersAndCollapsesCategories()
    {
        var store = NewStore(0);
        store.CommanderDeckCount = 40;
        store.CategoryRowsResult = [new CategoryKnowledgeRow("Ramp", "Bird", 4), new CategoryKnowledgeRow("Ramp", "Elf", 2), new CategoryKnowledgeRow("Junk", "Thing", 1)];
        store.Memberships.AddRange([new CategoryDeckMembership("Ramp", "Bird", 1), new CategoryDeckMembership("Ramp", "Elf", 2), new CategoryDeckMembership("Ramp", "Other", 3), new CategoryDeckMembership("Junk", "Thing", 4)]);
        var model = Assert.IsType<CommanderCategoryBreakdownViewModel>(Assert.IsType<PartialViewResult>(await Build(store).CommanderCategories("Krenko")).Model);
        Assert.Single(model.Summaries);
        Assert.Equal("Ramp", model.Summaries[0].Category);
    }

    [Fact]
    public async Task CommanderCategories_EmptyObservations_ReturnsPartial()
    {
        var result = await Build(NewStore(0)).CommanderCategories("Nobody");
        Assert.Empty(Assert.IsType<CommanderCategoryBreakdownViewModel>(Assert.IsType<PartialViewResult>(result).Model).Summaries);
    }

    [Fact]
    public async Task CommanderCategories_ProjectsCommanderDeckCount()
    {
        var store = NewStore(0);
        store.CommanderDeckCount = 40;
        var model = Assert.IsType<CommanderCategoryBreakdownViewModel>(Assert.IsType<PartialViewResult>(await Build(store).CommanderCategories("Krenko")).Model);
        Assert.Equal(40, model.CommanderDeckCount);
    }

    [Fact]
    public async Task CommanderCategories_PartialRendersRowsHeadersAndRoundedShares()
    {
        var html = await RenderPartialViewAsync("_CommanderCategoryBreakdown", new CommanderCategoryBreakdownViewModel { CommanderName = "Krenko", CommanderDeckCount = 40, Summaries = [new CommanderCategorySummary("Ramp", 1, 5, .126), new CommanderCategorySummary("Card Draw", 1, 20, .5)] });
        Assert.Contains("Category", html, StringComparison.Ordinal); Assert.Contains("% of decks", html, StringComparison.Ordinal); Assert.Contains("Decks", html, StringComparison.Ordinal);
        var body = Regex.Match(html, "<tbody>([\\s\\S]*?)</tbody>").Groups[1].Value;
        Assert.Equal(2, Regex.Matches(body, "<tr>").Count);
        Assert.Matches("<td>Ramp</td>[\\s\\S]*?<td>13%</td>[\\s\\S]*?<td>5</td>", body);
        Assert.Matches("<td>Card Draw</td>[\\s\\S]*?<td>50%</td>[\\s\\S]*?<td>20</td>", body);
    }

    [Fact]
    public async Task CommanderCategories_PartialRendersDeckCountBeforeTable()
    {
        var html = await RenderPartialViewAsync("_CommanderCategoryBreakdown", new CommanderCategoryBreakdownViewModel { CommanderDeckCount = 40, Summaries = [new CommanderCategorySummary("Ramp", 1, 5, .1)] });
        Assert.True(html.IndexOf("40", StringComparison.Ordinal) < html.IndexOf("<table", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CommanderCategories_PartialShareMatchesPublicPageUnderInvariantCulture()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUICulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
            var html = await RenderPartialViewAsync("_CommanderCategoryBreakdown", new CommanderCategoryBreakdownViewModel { CommanderDeckCount = 40, Summaries = [new CommanderCategorySummary("Ramp", 1, 5, .125)] });
            Assert.Contains("<td>12%</td>", html, StringComparison.Ordinal);
            Assert.DoesNotContain(" %</td>", html, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUICulture;
        }
    }

    [Fact]
    public async Task CommanderCategories_PartialEmptyStateHasNoTable()
    {
        var html = await RenderPartialViewAsync("_CommanderCategoryBreakdown", new CommanderCategoryBreakdownViewModel());
        Assert.Contains("class=\"admin-empty\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<table", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommanderCategories_PartialEscapesCommanderName()
    {
        var html = await RenderPartialViewAsync("_CommanderCategoryBreakdown", new CommanderCategoryBreakdownViewModel { CommanderName = "A < B" });
        Assert.Contains("A &lt; B", html, StringComparison.Ordinal);
        Assert.DoesNotContain("A < B", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommanderCategories_PreservesDoubleFacedName()
    {
        const string name = "Esika, God of the Tree // The Prismatic Bridge";
        var model = Assert.IsType<CommanderCategoryBreakdownViewModel>(Assert.IsType<PartialViewResult>(await Build(NewStore(0)).CommanderCategories(name)).Model);
        Assert.Equal(name, model.CommanderName);
    }

    [Fact]
    public void CommanderCategories_UsesQueryNameRouteContract()
    {
        var method = typeof(AdminHarvestController).GetMethod(nameof(AdminHarvestController.CommanderCategories))!;
        Assert.Equal("commander-categories", method.GetCustomAttributes(typeof(HttpGetAttribute), false).Cast<HttpGetAttribute>().Single().Template);
        Assert.IsType<FromQueryAttribute>(method.GetParameters()[0].GetCustomAttributes(typeof(FromQueryAttribute), false).Single());
    }

    private sealed class CountingCommanderCategoryService : ICommanderCategoryService
    {
        public int CallCount { get; private set; }
        public bool IncludeProcessedDeckCount { get; private set; }
        public Task<CommanderCategoryResult> LookupAsync(string commanderName, CancellationToken cancellationToken = default, bool includeProcessedDeckCount = true)
        {
            CallCount++;
            IncludeProcessedDeckCount = includeProcessedDeckCount;
            return Task.FromResult(new CommanderCategoryResult(
                commanderName,
                Array.Empty<CategoryKnowledgeRow>(),
                Array.Empty<CommanderCategorySummary>(),
                0,
                new CardDeckTotals(0, new Dictionary<string, int>())));
        }
    }

    private static HarvestScheduleSnapshot DefaultSchedule
        => new(null, Paused: false, DateTimeOffset.MinValue);

    private static HarvestUpdateScheduleSnapshot DefaultUpdateSchedule
        => new(null, Paused: false, DateTimeOffset.MinValue);

    /// <summary>Verifies schedule state precedence and unavailable or never-run facts.</summary>
    [Theory]
    [InlineData(false, false, false, "Off", "Off")]
    [InlineData(false, false, true, "Off", "Off")]
    [InlineData(false, true, true, "Paused", "Paused")]
    [InlineData(false, true, false, "On", "Unavailable")]
    [InlineData(true, false, false, "Off", "Off")]
    [InlineData(true, true, true, "Paused", "Paused")]
    [InlineData(true, true, false, "On", "Pending")]
    public async Task Disclosure_ScheduleFacts_RespectLiveState(bool stats, bool enabled, bool paused, string state, string next)
    {
        var model = CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), stats,
            new(enabled ? 15 : null, paused, DateTimeOffset.UnixEpoch),
            new(enabled ? 4 : null, paused, DateTimeOffset.UnixEpoch));
        var document = await RenderIndexAsync(model);
        foreach (var kind in new[] { "bulk", "update" })
        {
            var facts = document.QuerySelectorAll($"#harvest-{kind}-schedule dd");
            Assert.Equal(state == "On" ? kind == "bulk" ? "On, every 4 hours" : "On, every 15 minutes" : state, facts[0].TextContent.Trim());
            Assert.Equal(stats ? "Never" : "Unavailable", facts[1].TextContent.Trim());
            Assert.Equal(next, facts[2].TextContent.Trim());
        }
    }

    /// <summary>Verifies the Overview order and sole four-tile health strip.</summary>
    [Fact]
    public async Task Disclosure_Overview_RendersContractOrder()
    {
        var html = await RenderPartialViewAsync("Index", CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), true));
        var document = new HtmlParser().ParseDocument(html);
        var stack = document.QuerySelector("#harvest-panel-overview .admin-stack")!;
        var children = stack.Children;
        Assert.Single(document.QuerySelectorAll(".admin-stat-grid"));
        Assert.Equal(4, document.QuerySelectorAll(".admin-stat-grid .admin-stat-tile").Length);
        Assert.NotNull(children[1].QuerySelector("#harvest-status-live"));
        Assert.Equal(3, children[2].Children.Length);
        Assert.Equal("harvest-maintenance-status", children[3].Id);
        Assert.NotNull(children[4].QuerySelector("#harvest-run-log-heading"));
        Assert.Equal(new[] { "harvest-rate-card", "harvest-totals", "harvest-maintenance", "board-role-rebuild-schedule", "harvest-import-panel" }, children[5].Children.Select(element => element.Id));
    }

    /// <summary>Verifies SaveRate ConsumesPanelAndBannerAcrossRequests.</summary>
    [Theory]
    [InlineData(20)]
    [InlineData(999)]
    public async Task Disclosure_SaveRate_ConsumesPanelAndBannerAcrossRequests(int rate)
    {
        var controller = Build(NewStore(0));
        var provider = new StatefulPanelTempDataProvider();
        controller.TempData = new TempDataDictionary(controller.HttpContext, provider);
        await controller.SaveRate(rate, CancellationToken.None);
        controller.TempData.Save();
        controller.TempData = new TempDataDictionary(controller.HttpContext, provider);
        var first = Assert.IsType<AdminHarvestViewModel>(Assert.IsType<ViewResult>(await controller.Index()).Model);
        Assert.Equal(AdminHarvestViewModel.RatePanel, first.OpenPanel);
        var document = await RenderIndexAsync(first);
        Assert.True(document.QuerySelector("#harvest-rate-card")!.HasAttribute("open"));
        Assert.Equal(first.LastBanner, document.QuerySelector("[data-harvest-action-banner]")!.TextContent);
        Assert.False(string.IsNullOrEmpty(first.LastBanner));
        controller.TempData.Save();
        controller.TempData = new TempDataDictionary(controller.HttpContext, provider);
        var second = Assert.IsType<AdminHarvestViewModel>(Assert.IsType<ViewResult>(await controller.Index()).Model);
        Assert.Null(second.OpenPanel);
        Assert.Null(second.LastBanner);
        Assert.Empty((await RenderIndexAsync(second)).QuerySelectorAll("details[open]"));
    }

    /// <summary>Verifies PanelValue OpensOnlyMatchingPanel.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("unknown")]
    [InlineData(AdminHarvestViewModel.RatePanel)]
    [InlineData(AdminHarvestViewModel.MaintenancePanel)]
    [InlineData(AdminHarvestViewModel.BoardRolePanel)]
    [InlineData(AdminHarvestViewModel.ImportPanel)]
    public async Task Disclosure_PanelValue_OpensOnlyMatchingPanel(string? panel)
    {
        var model = CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), false) with { OpenPanel = panel, RatePerMinute = 20 };
        var document = await RenderIndexAsync(model);
        Assert.Equal(5, document.QuerySelectorAll("#harvest-panel-overview details").Length);
        var open = document.QuerySelectorAll("details[open]").Select(element => element.Id).ToArray();
        Assert.Equal(panel is null or "unknown" ? Array.Empty<string>() : new[] { panel }, open);
        Assert.Equal("DETAILS", document.QuerySelector("#harvest-rate-card")!.TagName);
        Assert.Contains("Archidekt rate", document.QuerySelector("#harvest-rate-card summary")!.TextContent);
        Assert.Contains("20 per minute", document.QuerySelector("#harvest-rate-card summary")!.TextContent);
    }

    /// <summary>Verifies MaintenanceState AppliesLoadRule.</summary>
    [Theory]
    [InlineData("starting", true)]
    [InlineData("running", true)]
    [InlineData("stalled", true)]
    [InlineData("stop-requested", true)]
    [InlineData("failed", true)]
    [InlineData("idle", false)]
    [InlineData("completed", false)]
    [InlineData("stopped", false)]
    [InlineData("interrupted", false)]
    [InlineData("refused", false)]
    public async Task Disclosure_MaintenanceState_AppliesLoadRule(string state, bool open)
    {
        var now = MaintenanceStatusFixtures.CanonicalNow(state);
        var model = CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), false) with { Maintenance = MaintenanceStatusFixtures.For(state, now), MaintenanceAsOfUtc = now };
        var document = await RenderIndexAsync(model);
        Assert.Equal(open, document.QuerySelector("#harvest-maintenance")!.HasAttribute("open"));
        Assert.Null(document.QuerySelector("details #harvest-status-live"));
        Assert.Null(document.QuerySelector("details #harvest-maintenance-status"));
        Assert.NotNull(document.QuerySelector("#harvest-maintenance-status"));
    }

    /// <summary>Verifies BoardRoleFailure AppliesLoadRule.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Disclosure_BoardRoleFailure_AppliesLoadRule(bool failed)
    {
        var model = CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), false) with
        {
            LastFailedBoardRoleSummaryRebuild = failed ? new BoardRoleSummaryBuildRecord { Status = BoardRoleSummaryBuildStatus.Failed } : null,
        };
        var document = await RenderIndexAsync(model);
        Assert.Equal(failed, document.QuerySelector("#board-role-rebuild-schedule")!.HasAttribute("open"));
    }

    /// <summary>Verifies Cancel IsSiblingOfLiveStatus.</summary>
    [Fact]
    public async Task Disclosure_Cancel_IsSiblingOfLiveStatus()
    {
        var model = CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), false) with { ActiveRun = CreateHarvestRun() with { State = HarvestRunState.Running } };
        var document = await RenderIndexAsync(model);
        var live = document.QuerySelector("#harvest-status-live")!;
        Assert.NotNull(live.ParentElement!.QuerySelector("form[action*=Cancel]"));
        Assert.Null(live.QuerySelector("form"));
        Assert.Null(document.QuerySelector("details #harvest-status-live"));
    }

    /// <summary>Verifies Totals RendersAvailableValuesOrUnavailable.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Disclosure_Totals_RendersAvailableValuesOrUnavailable(bool includesStats)
    {
        var model = CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), includesStats);
        if (model.Stats is { } stats)
        {
            model = model with
            {
                Stats = stats with
                {
                    TotalDecks30d = 17,
                    SkipReasonCounts = new Dictionary<string, int>(StringComparer.Ordinal)
                    {
                        ["wrong_size"] = 2,
                        ["fetch_failure"] = 1,
                    },
                },
            };
        }

        var document = await RenderIndexAsync(model);
        var totals = document.QuerySelector("#harvest-totals")!;
        Assert.False(totals.HasAttribute("open"));
        Assert.Equal("Totals and skipped decks", totals.QuerySelector("summary")!.FirstElementChild!.TextContent);
        Assert.Equal(includesStats ? "17 decks in 30 days, 3 skipped" : "Unavailable", totals.QuerySelector("summary")!.LastElementChild!.TextContent);
        if (includesStats)
        {
            Assert.Contains($"Decks processed in last 30 days: {model.Stats!.TotalDecks30d}", totals.TextContent);
            Assert.Contains($"Total observations: {model.Stats.TotalObservations}", totals.TextContent);
            Assert.NotNull(totals.QuerySelector("#harvest-skip-reasons"));
            Assert.Collection(totals.QuerySelectorAll("#harvest-skip-reasons .admin-badge"),
                chip => Assert.Equal("fetch_failure: 1", Assert.Single(chip.ChildNodes).TextContent),
                chip => Assert.Equal("wrong_size: 2", Assert.Single(chip.ChildNodes).TextContent));
        }
        else
        {
            Assert.Contains("Totals unavailable.", totals.TextContent);
        }
    }

    [Theory]
    [InlineData(false, null, false, "Requires PostgreSQL")]
    [InlineData(true, null, false, "Unavailable")]
    [InlineData(true, false, false, "Off")]
    [InlineData(true, true, false, "On, 03:00 UTC")]
    [InlineData(true, true, true, "On, 03:00 UTC, last rebuild failed")]
    public async Task Disclosure_BoardRoleRebuild_ShowsScheduleSummary(
        bool supported, bool? enabled, bool lastRebuildFailed, string expectedSummary)
    {
        var model = CreateHarvestViewModel([], false) with
        {
            SupportsBoardRoleSummaryRebuild = supported,
            BoardRoleSummarySchedule = enabled.HasValue ? new(enabled.Value, 3, null, DateTimeOffset.UnixEpoch) : null,
            LastFailedBoardRoleSummaryRebuild = lastRebuildFailed
                ? new() { Status = BoardRoleSummaryBuildStatus.Failed, ErrorText = "Rebuild error" }
                : null,
        };
        var document = await RenderIndexAsync(model);
        var summary = document.QuerySelector("#board-role-rebuild-schedule summary")!;

        Assert.Equal(expectedSummary, summary.LastElementChild!.TextContent);
        Assert.Null(summary.QuerySelector("dd"));
        Assert.DoesNotContain("Rebuild error", summary.TextContent);
    }

    [Theory]
    [InlineData("idle", "Idle")]
    [InlineData("running", "Running")]
    [InlineData("stop-requested", "Stop requested")]
    [InlineData("failed", "Failed")]
    public async Task Disclosure_Maintenance_ShowsStateLabel(string state, string expectedLabel)
    {
        var now = MaintenanceStatusFixtures.CanonicalNow(state);
        var model = CreateHarvestViewModel(Array.Empty<HarvestRunRow>(), false) with
        {
            Maintenance = MaintenanceStatusFixtures.For(state, now),
            MaintenanceAsOfUtc = now,
        };
        var document = await RenderIndexAsync(model);

        Assert.Equal(expectedLabel, document.QuerySelector("#harvest-maintenance summary [data-maintenance-summary]")!.TextContent);
    }

    [Fact]
    public async Task Disclosure_MaintenanceBanner_RendersLabelBeforeHeadlineAndDetails()
    {
        var model = CreateHarvestViewModel([], false);
        var document = await RenderIndexAsync(model);
        var banner = document.QuerySelector("#harvest-maintenance-status")!;

        Assert.Collection(banner.Children,
            label => Assert.Equal("Harvest maintenance", label.TextContent),
            headline => Assert.True(headline.HasAttribute("data-maintenance-headline")),
            details => Assert.True(details.HasAttribute("data-maintenance-details")));
    }

    [Fact]
    public async Task Disclosure_Overview_RendersFiveSummaryTitles()
    {
        var model = CreateHarvestViewModel([], false);
        var document = await RenderIndexAsync(model);
        var summaries = document.QuerySelectorAll("#harvest-panel-overview .admin-harvest__options > details > summary");

        Assert.Equal(
            new[] { "Archidekt rate", "Totals and skipped decks", "Harvest maintenance", "Board-role rebuild schedule", "Import a single URL" },
            summaries.Select(summary => (summary.ClassList.Contains("admin-card__title")
                ? summary
                : summary.QuerySelector(".admin-card__title"))?.TextContent.Trim()));
    }

    private static async Task<IHtmlDocument> RenderIndexAsync(AdminHarvestViewModel model)
        => new HtmlParser().ParseDocument(await RenderPartialViewAsync("Index", model));

    /// <summary>Verifies that every POST action matches its disclosure panel expectation.</summary>
    [Fact]
    public async Task Disclosure_PostActions_MatchPanelTable()
    {
        var panels = new Dictionary<string, string?>
        {
            [nameof(AdminHarvestController.MaintenanceDrain)] = AdminHarvestViewModel.MaintenancePanel,
            [nameof(AdminHarvestController.MaintenancePurge)] = AdminHarvestViewModel.MaintenancePanel,
            [nameof(AdminHarvestController.MaintenanceRefetch)] = AdminHarvestViewModel.MaintenancePanel,
            [nameof(AdminHarvestController.MaintenanceBackfill)] = AdminHarvestViewModel.MaintenancePanel,
            [nameof(AdminHarvestController.MaintenanceBackfillSourceHarvestedUtc)] = AdminHarvestViewModel.MaintenancePanel,
            [nameof(AdminHarvestController.MaintenanceRebuildBoardRoleSummary)] = AdminHarvestViewModel.MaintenancePanel,
            [nameof(AdminHarvestController.MaintenanceStop)] = AdminHarvestViewModel.MaintenancePanel,
            [nameof(AdminHarvestController.MaintenancePreview)] = AdminHarvestViewModel.MaintenancePanel,
            [nameof(AdminHarvestController.SaveBoardRoleSummarySchedule)] = AdminHarvestViewModel.BoardRolePanel,
            [nameof(AdminHarvestController.SubmitUrl)] = AdminHarvestViewModel.ImportPanel,
            [nameof(AdminHarvestController.SaveRate)] = AdminHarvestViewModel.RatePanel,
            [nameof(AdminHarvestController.ExportCommanders)] = null,
            [nameof(AdminHarvestController.RunNow)] = null,
            [nameof(AdminHarvestController.Cancel)] = null,
            [nameof(AdminHarvestController.SaveSchedule)] = null,
            [nameof(AdminHarvestController.PauseSchedule)] = null,
            [nameof(AdminHarvestController.ResumeSchedules)] = null,
            [nameof(AdminHarvestController.SaveUpdateSchedule)] = null,
            [nameof(AdminHarvestController.PauseUpdateSchedule)] = null,
        };
        var postActions = typeof(AdminHarvestController).GetMethods()
            .Where(method => method.IsDefined(typeof(HttpPostAttribute), inherit: true))
            .Select(method => method.Name);
        Assert.Equal(postActions.OrderBy(name => name), panels.Keys.OrderBy(name => name));

        foreach (var (action, panel) in panels)
        {
            var controller = Build(Preview(), maintenanceRunner: new StubHarvestMaintenanceRunner(),
                rebuild: new FakeCategoryKnowledgeStore());
            await InvokePanelAction(controller, action);
            if (panel is null)
            {
                Assert.False(controller.TempData.ContainsKey(OpenPanelKey), $"{action} recorded a disclosure panel.");
            }
            else
            {
                Assert.Equal(panel, controller.TempData[OpenPanelKey]);
            }
        }
    }

    private static async Task<IActionResult> InvokePanelAction(AdminHarvestController controller, string action, bool confirmed = false, string url = "", int hour = 3)
    {
        object? result = action switch
        {
            "SaveRate" => controller.SaveRate(20, CancellationToken.None),
            "SubmitUrl" => controller.SubmitUrl(url, CancellationToken.None),
            "SaveBoardRoleSummarySchedule" => controller.SaveBoardRoleSummarySchedule(true, hour, CancellationToken.None),
            "MaintenanceStop" => controller.MaintenanceStop(),
            "MaintenancePreview" => controller.MaintenancePreview(CancellationToken.None),
            nameof(AdminHarvestController.ExportCommanders) => controller.ExportCommanders(cancellationToken: CancellationToken.None),
            nameof(AdminHarvestController.RunNow) => controller.RunNow("bulk", 60, CancellationToken.None),
            nameof(AdminHarvestController.Cancel) => controller.Cancel(Guid.Empty, CancellationToken.None),
            nameof(AdminHarvestController.SaveSchedule) => controller.SaveSchedule(4, CancellationToken.None),
            nameof(AdminHarvestController.PauseSchedule) => controller.PauseSchedule(true, CancellationToken.None),
            nameof(AdminHarvestController.ResumeSchedules) => controller.ResumeSchedules(CancellationToken.None),
            nameof(AdminHarvestController.SaveUpdateSchedule) => controller.SaveUpdateSchedule(30, CancellationToken.None),
            nameof(AdminHarvestController.PauseUpdateSchedule) => controller.PauseUpdateSchedule(true, CancellationToken.None),
            _ => typeof(AdminHarvestController).GetMethod(action)!.Invoke(controller, new object[] { confirmed }),
        };
        return result is Task<IActionResult> task ? await task : Assert.IsAssignableFrom<IActionResult>(result);
    }

    /// <summary>Verifies MaintenanceActions RecordPanelOnSuccessAndRefusal.</summary>
    [Theory]
    [InlineData("MaintenanceDrain")]
    [InlineData("MaintenancePurge")]
    [InlineData("MaintenanceRefetch")]
    [InlineData("MaintenanceBackfill")]
    [InlineData("MaintenanceBackfillSourceHarvestedUtc")]
    [InlineData("MaintenanceRebuildBoardRoleSummary")]
    [InlineData("MaintenanceStop")]
    [InlineData("MaintenancePreview")]
    public async Task Disclosure_MaintenanceActions_RecordPanelOnSuccessAndRefusal(string action)
    {
        foreach (var confirmed in new[] { false, true })
        {
            foreach (var scenario in new[] { "idle", "running", "postgres-required", "preview-unavailable" })
            {
                var runner = new StubHarvestMaintenanceRunner();
                if (scenario == "running")
                {
                    runner.Status = MaintenanceStatusFixtures.For("running", MaintenanceStatusFixtures.CanonicalNow("running"));
                    runner.TryStartResult = HarvestMaintenanceStartResult.AlreadyActive;
                }
                var controller = Build(scenario == "preview-unavailable" ? Preview(null) : Preview(), maintenanceRunner: runner,
                    rebuild: new FakeCategoryKnowledgeStore { IsSupported = scenario != "postgres-required" });
                await InvokePanelAction(controller, action, confirmed);
                Assert.Equal(AdminHarvestViewModel.MaintenancePanel, controller.TempData[OpenPanelKey]);
            }
        }
    }

    /// <summary>Verifies BoardRolePost RecordsPanel.</summary>
    [Theory]
    [InlineData(true, 3)]
    [InlineData(true, 24)]
    [InlineData(false, 3)]
    public async Task Disclosure_BoardRolePost_RecordsPanel(bool supported, int hour)
    {
        var controller = Build(Preview(), rebuild: new FakeCategoryKnowledgeStore { IsSupported = supported });
        await InvokePanelAction(controller, "SaveBoardRoleSummarySchedule", hour: hour);
        Assert.Equal(AdminHarvestViewModel.BoardRolePanel, controller.TempData[OpenPanelKey]);
    }

    /// <summary>Verifies SubmitUrl RecordsPanel.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("https://example.com/decks/123")]
    [InlineData("https://archidekt.com/decks/123")]
    public async Task Disclosure_SubmitUrl_RecordsPanel(string url)
    {
        var controller = Build(NewStore(0));
        await InvokePanelAction(controller, "SubmitUrl", url: url);
        Assert.Equal(AdminHarvestViewModel.ImportPanel, controller.TempData[OpenPanelKey]);
    }

    /// <summary>Verifies CrossOrigin RecordsNeitherPanelNorBanner.</summary>
    [Theory]
    [InlineData("SaveRate")]
    [InlineData("SubmitUrl")]
    [InlineData("SaveBoardRoleSummarySchedule")]
    [InlineData("MaintenanceDrain")]
    [InlineData("MaintenancePurge")]
    [InlineData("MaintenanceRefetch")]
    [InlineData("MaintenanceBackfill")]
    [InlineData("MaintenanceBackfillSourceHarvestedUtc")]
    [InlineData("MaintenanceRebuildBoardRoleSummary")]
    [InlineData("MaintenanceStop")]
    [InlineData("MaintenancePreview")]
    public async Task Disclosure_CrossOrigin_RecordsNeitherPanelNorBanner(string action)
    {
        var controller = Build(NewStore(0), crossOrigin: true);
        AssertForbidden(await InvokePanelAction(controller, action, true, "https://archidekt.com/decks/123"));
        Assert.Empty(controller.TempData);
    }

    /// <summary>Verifies OutsideActions RecordNoPanel.</summary>
    [Fact]
    public async Task Disclosure_OutsideActions_RecordNoPanel()
    {
        var controller = Build(NewStore(0));
        await controller.RunNow("bulk", 900, CancellationToken.None);
        Assert.False(controller.TempData.ContainsKey(OpenPanelKey));
        await controller.Cancel(Guid.NewGuid(), CancellationToken.None);
        await controller.SaveSchedule(4, CancellationToken.None);
        await controller.PauseSchedule(true, CancellationToken.None);
        await controller.SaveUpdateSchedule(15, CancellationToken.None);
        await controller.PauseUpdateSchedule(true, CancellationToken.None);
        await controller.ResumeSchedules(CancellationToken.None);
        Assert.False(controller.TempData.ContainsKey(OpenPanelKey));
    }

    private sealed class StatefulPanelTempDataProvider : ITempDataProvider
    {
        private IDictionary<string, object> _values = new Dictionary<string, object>();
        /// <inheritdoc />
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>(_values);
        /// <inheritdoc />
        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
            _values = new Dictionary<string, object>(values);
        }
    }

    private sealed class StubTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = null!;
        public string ContentRootPath { get; set; } = string.Empty;
        public string EnvironmentName { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = null!;
        public string WebRootPath { get; set; } = string.Empty;
    }
}
