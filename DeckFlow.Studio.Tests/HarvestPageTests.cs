using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Orchestration;
using DeckFlow.Studio;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Xunit;

namespace DeckFlow.Studio.Tests
{
    public sealed class HarvestPageTests : BunitContext
    {
        private static readonly TimeSpan UiTimeout = TimeSpan.FromSeconds(15);

        // Per-test temp dir backing the AutoApproveSettingsStore so persistence assertions are isolated.
        private readonly string _autoApproveDir =
            Path.Combine(Path.GetTempPath(), "deckflow-harvest-autoapprove-" + Guid.NewGuid().ToString("N"));

        [Fact]
        public async Task HarvestPage_ConfirmBlock_Success_RecordsBlockAndRefreshesBadge()
        {
            var blocked = new MapBlockedStore();
            var index = new MapSiteIndexStore();
            var (cut, maint, _, _) = RenderHarvest(
                new[] { Vid("vidA") },
                blocked,
                index);

            await BrowseChannelAsync(cut);

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("T", cut.Markup);
                Assert.DoesNotContain(">Blocked<", cut.Markup);
            }, UiTimeout);

            await cut.InvokeAsync(() => cut.Find("button[aria-label='Block T']").Click());

            cut.WaitForAssertion(() => Assert.Contains("Confirm Block", cut.Markup));

            blocked.Blocked.Add("vidA");

            await cut.InvokeAsync(() => cut.Find("button[aria-label='Confirm block T']").Click());

            cut.WaitForAssertion(() => Assert.Contains("vidA", maint.BlockCalls), UiTimeout);

            // HSEL-01: once blocked, the row leaves the unharvested-only default view; show all to assert the badge.
            await cut.InvokeAsync(() => cut.Find("#showAllVideos").Change(true));

            cut.WaitForAssertion(() => Assert.Contains(">Blocked<", cut.Markup), UiTimeout);
        }

        [Fact]
        public async Task HarvestPage_ConfirmBlock_ResultFailure_ShowsErrorAndLeavesBadgeUnchanged()
        {
            var blocked = new MapBlockedStore();
            var index = new MapSiteIndexStore();
            var cannedBlock = new ContentMaintenanceResult
            {
                Success = false,
                Message = "Block failed",
            };

            var (cut, maint, _, _) = RenderHarvest(
                new[] { Vid("vidF") },
                blocked,
                index,
                cannedBlock);

            await BrowseChannelAsync(cut);

            await cut.InvokeAsync(() => cut.Find("button[aria-label='Block T']").Click());
            cut.WaitForAssertion(() => Assert.Contains("Confirm Block", cut.Markup));
            await cut.InvokeAsync(() => cut.Find("button[aria-label='Confirm block T']").Click());

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("vidF", maint.BlockCalls);
                Assert.Contains("Block failed", cut.Markup);
                Assert.Contains("Block Video", cut.Markup);
                Assert.DoesNotContain("Confirm Block", cut.Markup);
                Assert.DoesNotContain(">Blocked<", cut.Markup);
            }, UiTimeout);
        }

        [Fact]
        public async Task HarvestPage_ChannelBrowse_BlockedVideoRendersBlockedBadge()
        {
            var blocked = new MapBlockedStore();
            blocked.Blocked.Add("vidBlk");
            var index = new MapSiteIndexStore();

            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("vidBlk") },
                blocked,
                index);

            await BrowseChannelAsync(cut);
            // HSEL-01: blocked rows are hidden in the unharvested-only default view; show all to assert the badge.
            await cut.InvokeAsync(() => cut.Find("#showAllVideos").Change(true));

            cut.WaitForAssertion(() =>
            {
                Assert.Contains(">Blocked<", cut.Markup);
                Assert.True(cut.Find("button[aria-label='Block T']").HasAttribute("disabled"));
            });
        }

        [Fact]
        public async Task HarvestPage_AddToQueue_ZeroResolved_ShowsWarning()
        {
            var blocked = new MapBlockedStore();
            var index = new MapSiteIndexStore();
            var (cut, _, _, _) = RenderHarvest(
                Array.Empty<YouTubeChannelVideo>(),
                blocked,
                index,
                byIds: Array.Empty<YouTubeChannelVideo>());

            await cut.InvokeAsync(() => cut.Find("#pasteQueue").Change("notavideo"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Add to Queue", StringComparison.Ordinal)).Click());

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("No videos found for the pasted input", cut.Markup);
            });
        }

        [Fact]
        public async Task HarvestPage_BadgeArms_ApprovedAndPublished_RenderText()
        {
            var blocked = new MapBlockedStore();
            var index = new MapSiteIndexStore();
            index.Rows["vidApp"] = MakeIndexRow("vidApp", "approved", null, false);
            index.Rows["vidPub"] = MakeIndexRow("vidPub", "approved", DateTimeOffset.UtcNow, true);

            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("vidApp"), Vid("vidPub") },
                blocked,
                index);

            await BrowseChannelAsync(cut);
            // HSEL-01: approved/published rows are hidden in the unharvested-only default; show all to assert badges.
            await cut.InvokeAsync(() => cut.Find("#showAllVideos").Change(true));

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Approved", cut.Markup);
                Assert.Contains("Published", cut.Markup);
            });
        }

        [Fact]
        public async Task HarvestPage_MultiSelectHarvest_HarvestsOnlySelectedVideos()
        {
            var blocked = new MapBlockedStore();
            var index = new MapSiteIndexStore();
            var (cut, _, harv, _) = RenderHarvest(
                new[]
                {
                    Vid("v1", "Vid 1"),
                    Vid("v2", "Vid 2"),
                    Vid("v3", "Vid 3"),
                },
                blocked,
                index);

            await BrowseChannelAsync(cut);

            cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll("tbody tr").Count), UiTimeout);

            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Vid 1']").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Vid 2']").Change(true));

            cut.WaitForAssertion(() =>
            {
                var button = cut.FindAll("button").First(b => b.TextContent.Contains("Harvest Selected", StringComparison.Ordinal));
                Assert.False(button.HasAttribute("disabled"));
            });

            await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).Click());

            cut.WaitForAssertion(() =>
            {
                var allIds = harv.HarvestCalls.SelectMany(c => c ?? Array.Empty<string>()).ToList();
                Assert.Contains("v1", allIds);
                Assert.Contains("v2", allIds);
                Assert.DoesNotContain("v3", allIds);
                Assert.Equal(2, allIds.Count);
            }, UiTimeout);
        }

        [Fact]
        public async Task HarvestPage_Dispose_DoesNotCancelRunningHarvestJob()
        {
            var blocked = new MapBlockedStore();
            var index = new MapSiteIndexStore();
            var runner = new HarvestJobRunner();
            var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var harv = new RecordingHarvestOrchestrator
            {
                StartedSignal = started,
                ReleaseSignal = release,
            };

            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("v1", "Vid 1") },
                blocked,
                index,
                harv: harv,
                runner: runner);

            await BrowseChannelAsync(cut);

            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Vid 1']").Change(true));
            cut.WaitForAssertion(() =>
            {
                var button = cut.FindAll("button").First(b => b.TextContent.Contains("Harvest Selected", StringComparison.Ordinal));
                Assert.False(button.HasAttribute("disabled"));
            });

            await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).Click());

            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cut.WaitForAssertion(() => Assert.True(runner.IsRunning));

            cut.Dispose();

            Assert.True(runner.IsRunning);

            // Reconnect: render a fresh Harvest against the SAME already-registered services
            // (bUnit forbids re-registering services after the first render, so we cannot call
            // RenderHarvest again — the singleton runner is already in the container).
            runner.AppendLog("reconnect log line");
            var reconnected = Render<Harvest>();
            WaitForPageReady(reconnected);

            reconnected.WaitForAssertion(() => Assert.Contains("keeps running in the background if you switch pages", reconnected.Markup));
            Assert.Contains("reconnect log line", reconnected.Markup);

            release.TrySetResult(true);

            reconnected.WaitForAssertion(() => Assert.False(runner.IsRunning), UiTimeout);
        }

        [Fact]
        public void AutoApprove_DefaultRender_ShowsToggleOnAndCutoffFive()
        {
            var (cut, _, _, _) = RenderHarvest(
                Array.Empty<YouTubeChannelVideo>(),
                new MapBlockedStore(),
                new MapSiteIndexStore());

            Assert.Contains("Auto-approve", cut.Markup);
            var toggle = cut.Find("#autoApproveEnabled");
            Assert.True(toggle.HasAttribute("checked"));
            var cutoff = cut.Find("#autoApproveCutoff");
            Assert.Equal("5", cutoff.GetAttribute("value"));
            Assert.False(cutoff.HasAttribute("disabled"));
        }

        [Fact]
        public async Task AutoApprove_ToggleOff_SavesDisabledAndDisablesCutoffInput()
        {
            var (cut, _, _, _) = RenderHarvest(
                Array.Empty<YouTubeChannelVideo>(),
                new MapBlockedStore(),
                new MapSiteIndexStore());

            await cut.InvokeAsync(() => cut.Find("#autoApproveEnabled").Change(false));

            // Persisted to disk (D-04/D-07): a fresh store over the same dir reads back Enabled=false.
            // WaitForAssertion so the async save handler settles before the reload is read.
            cut.WaitForAssertion(() => Assert.False(new AutoApproveSettingsStore(_autoApproveDir).Load().Enabled));

            cut.WaitForAssertion(() => Assert.True(cut.Find("#autoApproveCutoff").HasAttribute("disabled")));
        }

        [Fact]
        public async Task AutoApprove_ChangeCutoff_SavesNewCutoff()
        {
            var (cut, _, _, _) = RenderHarvest(
                Array.Empty<YouTubeChannelVideo>(),
                new MapBlockedStore(),
                new MapSiteIndexStore());

            await cut.InvokeAsync(() => cut.Find("#autoApproveCutoff").Change("7"));

            // WaitForAssertion so the async save handler settles before the reload is read.
            cut.WaitForAssertion(() => Assert.Equal(7, new AutoApproveSettingsStore(_autoApproveDir).Load().Cutoff));
        }

        // ── One-click harvest→auto-distill→auto-approve (AUTO-01 / AUTO-02, Plan 03) ──────────

        [Fact]
        public async Task OneClick_Subscription_HarvestsThenDistillsHarvestReadyIds_NoManualClick()
        {
            // SUBSCRIPTION: 1 selected video, harvest leaves it pending → distilled inline. SC1.
            var blocked = new MapBlockedStore();
            var index = new MapSiteIndexStore();
            var distill = new RecordingDistillOrchestrator
            {
                Pending = new[] { Pending("v1") },
                LiveResult = new DistillResult
                {
                    Success = true,
                    VideosDistilled = 1,
                    DistilledVideos = new[] { Distilled("v1", 6) },
                },
            };

            var (cut, _, _, _) = RenderHarvest(new[] { Vid("v1", "Vid 1") }, blocked, index, distill: distill);

            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Vid 1']").Change(true));
            await ClickOneClickAsync(cut);

            cut.WaitForAssertion(() =>
            {
                Assert.True(distill.LiveDistillCalled);
                var ids = distill.DistillCalls.SelectMany(c => c ?? Array.Empty<string>()).ToList();
                Assert.Equal(new[] { "v1" }, ids);
            }, UiTimeout);
        }

        [Fact]
        public async Task OneClick_MixedBatch_DistillsOnlyHarvestReadyIds()
        {
            // HIGH #2: 3 selected, harvest leaves only 2 pending (v2 skipped/no-caption). v3 is
            // already-distilled so ListPendingDistillAsync omits it. DistillAsync gets exactly v1.
            var blocked = new MapBlockedStore();
            var index = new MapSiteIndexStore();
            var distill = new RecordingDistillOrchestrator
            {
                // Only v1 is harvest-ready and selected; v2 not pending (no caption); v4 pending but not selected.
                Pending = new[] { Pending("v1"), Pending("v4") },
                LiveResult = new DistillResult { Success = true, VideosDistilled = 1 },
            };

            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("v1", "Vid 1"), Vid("v2", "Vid 2"), Vid("v3", "Vid 3") },
                blocked,
                index,
                distill: distill);

            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Vid 1']").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Vid 2']").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Vid 3']").Change(true));
            await ClickOneClickAsync(cut);

            cut.WaitForAssertion(() =>
            {
                Assert.True(distill.LiveDistillCalled);
                var ids = distill.DistillCalls.SelectMany(c => c ?? Array.Empty<string>()).ToList();
                // v2 (not pending) and v3 (already-distilled, not pending) and v4 (not selected) excluded.
                Assert.Equal(new[] { "v1" }, ids);
            }, UiTimeout);
        }

        [Fact]
        public async Task OneClick_AutoApproveOn_AboveCutoff_ApprovesNaturalKey()
        {
            // SC2: a 6-clip distill with cutoff 5 + auto-approve ON → SetApprovalStatusAsync('approved').
            var blocked = new MapBlockedStore();
            var index = new MapSiteIndexStore();
            var distill = new RecordingDistillOrchestrator
            {
                Pending = new[] { Pending("v1") },
                LiveResult = new DistillResult
                {
                    Success = true,
                    VideosDistilled = 1,
                    DistilledVideos = new[] { Distilled("v1", 6) },
                },
            };

            var (cut, _, _, _) = RenderHarvest(new[] { Vid("v1", "Vid 1") }, blocked, index, distill: distill);

            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Vid 1']").Change(true));
            await ClickOneClickAsync(cut);

            cut.WaitForAssertion(() =>
            {
                Assert.Single(index.ApprovalBatchCalls);
                var (keys, status) = index.ApprovalBatchCalls[0];
                Assert.Equal("approved", status);
                Assert.Contains(keys, k => k.Value == "v1");
            }, UiTimeout);
        }

        [Fact]
        public async Task OneClick_AutoApproveOn_BelowCutoff_NotApproved()
        {
            // SC2: a 3-clip distill with cutoff 5 → below cutoff → its key is NOT in the approved batch.
            var blocked = new MapBlockedStore();
            var index = new MapSiteIndexStore();
            var distill = new RecordingDistillOrchestrator
            {
                Pending = new[] { Pending("v1") },
                LiveResult = new DistillResult
                {
                    Success = true,
                    VideosDistilled = 1,
                    DistilledVideos = new[] { Distilled("v1", 3) },
                },
            };

            var (cut, _, _, _) = RenderHarvest(new[] { Vid("v1", "Vid 1") }, blocked, index, distill: distill);

            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Vid 1']").Change(true));
            await ClickOneClickAsync(cut);

            // No video qualifies → no batch approval call at all (empty list is skipped).
            cut.WaitForAssertion(() => Assert.Contains("review", cut.Markup, StringComparison.OrdinalIgnoreCase), UiTimeout);
            Assert.Empty(index.ApprovalBatchCalls);
        }

        [Fact]
        public async Task OneClick_AutoApproveOff_NeverApproves()
        {
            // SC3 / D-04: auto-approve OFF → SetApprovalStatusAsync('approved') is never called.
            new AutoApproveSettingsStore(_autoApproveDir).Save(new AutoApproveSettings(false, 5));

            var blocked = new MapBlockedStore();
            var index = new MapSiteIndexStore();
            var distill = new RecordingDistillOrchestrator
            {
                Pending = new[] { Pending("v1") },
                LiveResult = new DistillResult
                {
                    Success = true,
                    VideosDistilled = 1,
                    DistilledVideos = new[] { Distilled("v1", 9) },
                },
            };

            var (cut, _, _, _) = RenderHarvest(new[] { Vid("v1", "Vid 1") }, blocked, index, distill: distill);

            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Vid 1']").Change(true));
            await ClickOneClickAsync(cut);

            cut.WaitForAssertion(() => Assert.True(distill.LiveDistillCalled), UiTimeout);
            Assert.Empty(index.ApprovalBatchCalls);
        }

        [Fact]
        public async Task OneClick_Metered_DoesNotDistill_ShowsRequiresSubscription()
        {
            // SC4 / HIGH #1: metered provider → one-click does NOT call DistillAsync and shows the message.
            var blocked = new MapBlockedStore();
            var index = new MapSiteIndexStore();
            var distill = new RecordingDistillOrchestrator
            {
                Pending = new[] { Pending("v1") },
            };

            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("v1", "Vid 1") },
                blocked,
                index,
                distill: distill,
                isSubscriptionProvider: false);

            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Vid 1']").Change(true));
            await cut.InvokeAsync(() => cut.FindAll("button")
                .First(b => b.TextContent.Contains("Harvest + Auto-distill", StringComparison.Ordinal))
                .Click());

            cut.WaitForAssertion(
                () => Assert.Contains("subscription provider", cut.Markup, StringComparison.OrdinalIgnoreCase),
                UiTimeout);
            Assert.False(distill.LiveDistillCalled);
            Assert.Empty(index.ApprovalBatchCalls);
        }

        [Fact]
        public async Task OneClick_Metered_HarvestFailure_ShowsRequiresSubscription()
        {
            var harv = new RecordingHarvestOrchestrator
            {
                Result = new HarvestResult { Success = false, Message = "Harvest failed" },
            };
            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("v1", "Vid 1") },
                new MapBlockedStore(),
                new MapSiteIndexStore(),
                harv: harv,
                isSubscriptionProvider: false);

            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Vid 1']").Change(true));
            await cut.InvokeAsync(() => cut.FindAll("button")
                .First(b => b.TextContent.Contains("Harvest + Auto-distill", StringComparison.Ordinal))
                .Click());

            cut.WaitForAssertion(
                () => Assert.Contains("subscription provider", cut.Markup, StringComparison.OrdinalIgnoreCase),
                UiTimeout);
            Assert.DoesNotContain("Harvest completed", cut.Markup, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task OneClick_ContinueOnFailure_SurfacesFailedIds()
        {
            // D-10: DistillFailed>0 → action still completes and lists the failed ids.
            var blocked = new MapBlockedStore();
            var index = new MapSiteIndexStore();
            var distill = new RecordingDistillOrchestrator
            {
                Pending = new[] { Pending("v1"), Pending("v2") },
                LiveResult = new DistillResult
                {
                    Success = true,
                    VideosDistilled = 1,
                    DistillFailed = 1,
                    FailedVideoIds = new[] { "v2" },
                    DistilledVideos = new[] { Distilled("v1", 7) },
                },
            };

            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("v1", "Vid 1"), Vid("v2", "Vid 2") },
                blocked,
                index,
                distill: distill);

            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Vid 1']").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Vid 2']").Change(true));
            await ClickOneClickAsync(cut);

            cut.WaitForAssertion(() => Assert.Contains("v2", cut.Markup), UiTimeout);
        }

        [Fact]
        public async Task OneClick_OutcomeCard_ShowsCanonicalCounts()
        {
            // D-11: one card with harvested/distilled/auto-approved/left-in-review/dropped/failed.
            var blocked = new MapBlockedStore();
            var index = new MapSiteIndexStore();
            var distill = new RecordingDistillOrchestrator
            {
                Pending = new[] { Pending("v1"), Pending("v2") },
                LiveResult = new DistillResult
                {
                    Success = true,
                    VideosDistilled = 2,
                    VideosFiltered = 0,
                    DistilledVideos = new[] { Distilled("v1", 6), Distilled("v2", 3) },
                },
            };

            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("v1", "Vid 1"), Vid("v2", "Vid 2") },
                blocked,
                index,
                distill: distill);

            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Vid 1']").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Vid 2']").Change(true));
            await ClickOneClickAsync(cut);

            cut.WaitForAssertion(() =>
            {
                // harvested 2, distilled 2, auto-approved 1 (only v1 >=5), left-in-review 1.
                Assert.Contains("Auto-approved", cut.Markup);
                Assert.Contains("review", cut.Markup, StringComparison.OrdinalIgnoreCase);
                // One approval batch for the single qualifying key.
                Assert.Single(index.ApprovalBatchCalls);
                Assert.Single(index.ApprovalBatchCalls[0].Keys);
            }, UiTimeout);
        }

        [Fact]
        public async Task ManualStageB_Subscription_SharedAutoApprove_ApprovesAboveCutoff()
        {
            // D-09 reuse: the manual fallback "Run Distill" (subscription) also auto-approves >=cutoff
            // via the SAME shared step. Load harvested → select → Run Distill → SetApprovalStatusAsync.
            var blocked = new MapBlockedStore();
            var index = new MapSiteIndexStore();
            var distill = new RecordingDistillOrchestrator
            {
                Pending = new[] { Pending("v1") },
                LiveResult = new DistillResult
                {
                    Success = true,
                    VideosDistilled = 1,
                    DistilledVideos = new[] { Distilled("v1", 8) },
                },
            };

            var (cut, _, _, _) = RenderHarvest(
                Array.Empty<YouTubeChannelVideo>(),
                blocked,
                index,
                distill: distill);

            // Load the DB-backed pending-distill list (status Harvested).
            await cut.InvokeAsync(() => cut.FindAll("button")
                .First(b => b.TextContent.Contains("Load harvested", StringComparison.Ordinal))
                .Click());
            cut.WaitForAssertion(() => Assert.Contains("Select v1", cut.Markup), UiTimeout);

            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select v1']").Change(true));

            cut.WaitForAssertion(() =>
            {
                var button = cut.FindAll("button").First(b => b.TextContent.Contains("Run Distill", StringComparison.Ordinal));
                Assert.False(button.HasAttribute("disabled"));
            });

            await cut.InvokeAsync(() => cut.FindAll("button")
                .First(b => b.TextContent.Contains("Run Distill", StringComparison.Ordinal))
                .Click());

            cut.WaitForAssertion(() =>
            {
                Assert.Single(index.ApprovalBatchCalls);
                var (keys, status) = index.ApprovalBatchCalls[0];
                Assert.Equal("approved", status);
                Assert.Contains(keys, k => k.Value == "v1");
            }, UiTimeout);
        }

        [Fact]
        public async Task Distill_ExplicitRedistillCompletes_ShowsKeptAndSkippedVideos()
        {
            const string keptId = "existing-video";
            const string skippedId = "skipped-video";
            var index = new MapSiteIndexStore();
            index.Rows[keptId] = MakeIndexRow(keptId, "approved", null, false);
            index.Rows[skippedId] = MakeIndexRow(skippedId, "approved", null, false);
            var distill = new RecordingDistillOrchestrator
            {
                LiveResult = new DistillResult
                {
                    Success = true,
                    KeptVideos = [new KeptDistillVideoResult(keptId, "classifier dropped the new distill")],
                    SkippedVideoIds = [skippedId],
                },
            };
            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid(keptId, "Existing video"), Vid(skippedId, "Skipped video") },
                new MapBlockedStore(), index, distill: distill);

            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("#showAllVideos").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Existing video']").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Skipped video']").Change(true));
            await cut.InvokeAsync(() => cut.Find("#redistillCheck1").Change(true));
            await cut.InvokeAsync(() => cut.Find("#redistillCheck2").Change(true));
            await cut.InvokeAsync(() => cut.FindAll("button")
                .Single(button => button.TextContent.Contains("Run Distill", StringComparison.Ordinal)).Click());

            cut.WaitForAssertion(() =>
            {
                Assert.True(distill.LastLiveRedistill);
                var card = cut.FindAll(".card.border-success")
                    .Single(element => element.QuerySelector("h3")?.TextContent == "Distill complete");
                var kept = card.QuerySelectorAll("dt")
                    .Single(label => label.TextContent == "Kept existing:").NextElementSibling!;
                Assert.StartsWith("1", kept.TextContent.Trim());
                Assert.Equal("existing-video: classifier dropped the new distill",
                    Assert.Single(kept.QuerySelectorAll("li")).TextContent);
                Assert.Equal("Skipped video IDs: skipped-video",
                    Assert.Single(card.QuerySelectorAll(".alert-warning")).TextContent.Trim());
            }, UiTimeout);
        }

        /// <summary>Verifies that both confirmations are required again after a live run.</summary>
        [Theory]
        [InlineData(false, "Approved", true)]
        [InlineData(true, "Published", true)]
        [InlineData(true, "Published", false)]
        public async Task Distill_AlreadyDistilledSelection_RequiresBothConfirmations(
            bool published, string badge, bool success)
        {
            const string videoId = "existing-video";
            var index = new MapSiteIndexStore();
            index.Rows[videoId] = MakeIndexRow(videoId, "approved", published ? DateTimeOffset.UnixEpoch : null, published);
            var distill = new RecordingDistillOrchestrator
            {
                LiveResult = new DistillResult { Success = success },
            };
            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid(videoId, "Existing video") }, new MapBlockedStore(), index, distill: distill);

            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("#showAllVideos").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Existing video']").Change(true));

            var runButton = () => cut.FindAll("button")
                .Single(button => button.TextContent.Contains("Run Distill", StringComparison.Ordinal));
            Assert.Contains(badge, cut.Markup);
            Assert.Contains("have already been distilled", cut.Markup);
            Assert.False(cut.Find("#redistillCheck1").HasAttribute("checked"));
            Assert.Empty(cut.FindAll("#redistillCheck2"));
            Assert.True(runButton().HasAttribute("disabled"));
            Assert.Empty(distill.DistillCalls);

            await cut.InvokeAsync(() => cut.Find("#redistillCheck1").Change(true));
            Assert.False(cut.Find("#redistillCheck2").HasAttribute("checked"));
            Assert.True(runButton().HasAttribute("disabled"));
            Assert.Empty(distill.DistillCalls);

            await cut.InvokeAsync(() => cut.Find("#redistillCheck2").Change(true));
            Assert.False(runButton().HasAttribute("disabled"));
            await cut.InvokeAsync(() => runButton().Click());

            cut.WaitForAssertion(() =>
            {
                Assert.Equal(new[] { videoId }, Assert.Single(distill.DistillCalls));
                Assert.True(distill.LastLiveRedistill);
                Assert.False(cut.Find("#redistillCheck1").HasAttribute("checked"));
                Assert.Empty(cut.FindAll("#redistillCheck2"));
                Assert.True(runButton().HasAttribute("disabled"));
            }, UiTimeout);

            await cut.InvokeAsync(() => cut.Find("#redistillCheck1").Change(true));
            Assert.False(cut.Find("#redistillCheck2").HasAttribute("checked"));
            Assert.True(runButton().HasAttribute("disabled"));
        }

        [Fact]
        public async Task PendingDistill_FilteredVideo_IsReadyAndRunsWithoutRedistillConfirm()
        {
            var distill = new RecordingDistillOrchestrator
            {
                Pending = new[] { Pending("vf1", "filtered") },
            };

            var (cut, _, _, _) = RenderHarvest(
                Array.Empty<YouTubeChannelVideo>(),
                new MapBlockedStore(),
                new MapSiteIndexStore(),
                distill: distill);

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Select vf1", cut.Markup);
                Assert.Contains("Filtered", cut.Markup);
            }, UiTimeout);

            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select vf1']").Change(true));

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Videos selected to distill: 1", cut.Markup);
                var button = cut.FindAll("button").First(b => b.TextContent.Contains("Run Distill", StringComparison.Ordinal));
                Assert.False(button.HasAttribute("disabled"));
            });

            await cut.InvokeAsync(() => cut.FindAll("button")
                .First(b => b.TextContent.Contains("Run Distill", StringComparison.Ordinal))
                .Click());

            cut.WaitForAssertion(() =>
            {
                Assert.True(distill.LiveDistillCalled);
                var ids = distill.DistillCalls.SelectMany(c => c ?? Array.Empty<string>()).ToList();
                Assert.Contains("vf1", ids);
            }, UiTimeout);
        }

        [Fact]
        public async Task PendingDistill_FailedVideo_RendersDangerBadgeAndCanBeSelected()
        {
            var distill = new RecordingDistillOrchestrator
            {
                Pending = new[] { Pending("failed-video", "failed") },
            };

            var (cut, _, _, _) = RenderHarvest(
                Array.Empty<YouTubeChannelVideo>(),
                new MapBlockedStore(),
                new MapSiteIndexStore(),
                distill: distill);

            cut.WaitForAssertion(() =>
            {
                var row = cut.Find("input[aria-label='Select failed-video']").Closest("tr")!;
                Assert.Equal("Failed", row.QuerySelector(".badge")?.TextContent);
                Assert.Contains("bg-danger", row.QuerySelector(".badge")!.ClassList);
            }, UiTimeout);

            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select failed-video']").Change(true));

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Videos selected to distill: 1", cut.Markup);
                var button = cut.FindAll("button").First(b => b.TextContent.Contains("Run Distill", StringComparison.Ordinal));
                Assert.False(button.HasAttribute("disabled"));
            });
        }

        [Theory]
        [InlineData("failed")]
        [InlineData("filtered")]
        public void PendingDistill_RendersStoredReasonUnderTitle(string status)
        {
            const string reason = "Stored distill reason";
            var distill = new RecordingDistillOrchestrator
            {
                Pending = new[] { Pending("reason-video", status) with { DistillReason = reason } },
            };

            var (cut, _) = RenderPending(distill);

            cut.WaitForAssertion(() =>
            {
                var title = cut.Find("input[aria-label='Select reason-video']").Closest("tr")!.QuerySelector("td a")!;
                Assert.Equal(reason, title.NextElementSibling?.TextContent);
                Assert.Contains("text-muted", title.NextElementSibling!.ClassList);
            }, UiTimeout);
        }

        [Fact]
        public void PendingDistill_AutoLoadsOnInit_WithoutClick()
        {
            // The distill list populates on page init so harvested-but-not-distilled videos are
            // visible without clicking "Load harvested".
            var distill = new RecordingDistillOrchestrator
            {
                Pending = new[] { Pending("v1") },
            };

            var (cut, _) = RenderPending(distill);

            cut.WaitForAssertion(() => Assert.Contains("Select v1", cut.Markup), UiTimeout);
        }

        [Fact]
        public async Task PendingDistill_RowShowsActionsAndBlockConfirmationCanBeCancelled()
        {
            var distill = new RecordingDistillOrchestrator { Pending = new[] { Pending("pending-video") } };
            var (cut, maint) = RenderPending(distill);

            Assert.Equal("Skip", cut.Find("button[aria-label='Skip pending-video']").TextContent.Trim());
            Assert.Equal("Block Video", cut.Find("button[aria-label='Block pending-video']").TextContent.Trim());

            await cut.InvokeAsync(() => cut.Find("button[aria-label='Block pending-video']").Click());
            Assert.Equal("Confirm Block", cut.Find("button[aria-label='Confirm block pending-video']").TextContent.Trim());
            Assert.Contains("This will delete KB artifacts.", cut.Markup);

            await cut.InvokeAsync(() => cut.Find("button[aria-label='Keep pending-video']").Click());

            Assert.Empty(maint.BlockCalls);
            Assert.Empty(cut.FindAll("button[aria-label='Confirm block pending-video']"));
            Assert.Single(cut.FindAll("button[aria-label='Block pending-video']"));
        }

        [Theory]
        [InlineData(false, "pending-skip", false)]
        [InlineData(true, "pending-block", false)]
        [InlineData(false, "pending-slow-reload", true)]
        public async Task PendingDistill_RowActionRemovesRowThroughReload(bool block, string videoId, bool slowReload)
        {
            var skipped = new FakeSkippedVideoStore();
            var blocked = new MapBlockedStore();
            var distill = new RecordingDistillOrchestrator { Pending = new[] { Pending(videoId) } };
            var (cut, maint) = RenderPending(distill, blocked: blocked, skipped: skipped);
            var sessionState = Services.GetRequiredService<HarvestSessionState>();
            var initialVersion = sessionState.Version;

            if (block)
            {
                await cut.InvokeAsync(() => cut.Find($"button[aria-label='Block {videoId}']").Click());
                await cut.InvokeAsync(() => cut.Find($"button[aria-label='Confirm block {videoId}']").Click());
            }
            else
            {
                await cut.InvokeAsync(() => cut.Find($"button[aria-label='Skip {videoId}']").Click());
            }

            cut.WaitForAssertion(() =>
            {
                if (block)
                {
                    Assert.Equal(videoId, Assert.Single(maint.BlockCalls));
                }
                else
                {
                    Assert.Equal(videoId, Assert.Single(skipped.AddCalls));
                }

                Assert.Equal(initialVersion + 1, sessionState.Version);
                Assert.Empty(cut.FindAll($"input[aria-label='Select {videoId}']"));
            }, UiTimeout);

            if (block)
            {
                // Why: the maintenance fake records the call independently of the block store fake.
                blocked.Blocked.Add(videoId);
            }

            distill.Pending = new[] { Pending(videoId), Pending("another-video") };
            if (slowReload)
            {
                distill.PendingLoader = async ct =>
                {
                    await Task.Delay(1200, ct);
                    return distill.Pending;
                };
            }

            await ReloadPendingDistillAsync(cut);

            cut.WaitForAssertion(() =>
            {
                Assert.Single(cut.FindAll("input[aria-label='Select another-video']"));
                Assert.Empty(cut.FindAll($"input[aria-label='Select {videoId}']"));
            }, UiTimeout);
        }

        [Fact]
        public async Task PendingDistill_ConfirmBlockFailureRetainsRowAndShowsError()
        {
            var failure = new ContentMaintenanceResult { Success = false, Message = "Could not block pending video." };
            var distill = new RecordingDistillOrchestrator { Pending = new[] { Pending("pending-failure") } };
            var (cut, maint) = RenderPending(distill, cannedBlock: failure);

            await cut.InvokeAsync(() => cut.Find("button[aria-label='Block pending-failure']").Click());
            await cut.InvokeAsync(() => cut.Find("button[aria-label='Confirm block pending-failure']").Click());

            cut.WaitForAssertion(() =>
            {
                Assert.Equal("pending-failure", Assert.Single(maint.BlockCalls));
                Assert.Single(cut.FindAll("input[aria-label='Select pending-failure']"));
                Assert.Single(cut.FindAll("button[aria-label='Block pending-failure']"));
                Assert.Contains(failure.Message!, cut.Markup);
            }, UiTimeout);
        }

        [Fact]
        public async Task PendingDistill_SuccessfulSkipClearsPreviousRowError()
        {
            const string error = "Could not block pending video.";
            var failure = new ContentMaintenanceResult { Success = false, Message = error };
            var distill = new RecordingDistillOrchestrator { Pending = new[] { Pending("pending-video") } };
            var (cut, _) = RenderPending(distill, cannedBlock: failure);

            await cut.InvokeAsync(() => cut.Find("button[aria-label='Block pending-video']").Click());
            await cut.Find("button[aria-label='Confirm block pending-video']")
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            Assert.Contains(cut.FindAll(".alert-danger"), alert => alert.TextContent.Trim() == error);

            await cut.Find("button[aria-label='Skip pending-video']")
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            Assert.Empty(cut.FindAll("input[aria-label='Select pending-video']"));
            Assert.DoesNotContain(cut.FindAll(".alert-danger"), alert => alert.TextContent.Trim() == error);
        }

        [Fact]
        public void PendingDistill_AutoLoadExcludesPreviouslySkippedVideos()
        {
            var skipped = new FakeSkippedVideoStore();
            skipped.Seed("already-skipped");
            var distill = new RecordingDistillOrchestrator
            {
                Pending = new[] { Pending("already-skipped"), Pending("available-video") },
            };
            var (cut, _) = RenderPending(distill, skipped: skipped);

            Assert.Single(cut.FindAll("input[aria-label='Select available-video']"));
            Assert.Empty(cut.FindAll("input[aria-label='Select already-skipped']"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task PendingDistill_ReopensWithRowAfterRemovingExclusion(bool unblock)
        {
            var blocked = new MapBlockedStore();
            if (unblock)
            {
                blocked.Blocked.Add("pending-video");
            }

            var distill = new RecordingDistillOrchestrator { Pending = new[] { Pending("pending-video") } };
            var (cut, maint, _, _) = RenderHarvest(
                new[] { Vid("pending-video", "Browse title") }, blocked, new MapSiteIndexStore(), distill: distill);
            await BrowseChannelAsync(cut);

            if (!unblock)
            {
                Assert.Single(cut.FindAll("input[aria-label='Select pending-video']"));
                await cut.Find("button[aria-label='Skip pending-video']")
                    .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            }

            Assert.Empty(cut.FindAll("input[aria-label='Select pending-video']"));
            await cut.InvokeAsync(() => cut.Find("#showHiddenVideos").Change(true));

            if (unblock)
            {
                var button = cut.Find("button[aria-label='Un-block Browse title']");
                // The maintenance fake records the call without updating the block store.
                blocked.Blocked.Remove("pending-video");
                await button.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
                Assert.Equal("pending-video", Assert.Single(maint.UnblockCalls));
            }
            else
            {
                await cut.Find("button[aria-label='Un-skip Browse title']")
                    .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            }

            cut.Dispose();
            var reopened = Render<Harvest>();
            WaitForPageReady(reopened);
            Assert.Single(reopened.FindAll("input[aria-label='Select pending-video']"));
        }

        [Fact]
        public async Task Browse_ReopensWithVisibleRowAfterExternalUnskip()
        {
            var skipped = new FakeSkippedVideoStore();
            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("browse-video", "Browse title") }, new MapBlockedStore(), new MapSiteIndexStore(),
                skipped: skipped);
            await BrowseChannelAsync(cut);
            await cut.Find("button[aria-label='Skip Browse title']")
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            await cut.InvokeAsync(() => cut.Find("#showHiddenVideos").Change(true));
            Assert.Single(cut.FindAll("button[aria-label='Un-skip Browse title']"));

            var reopened = await ReopenHarvestAsync(cut, async () =>
            {
                Assert.True(await skipped.RemoveSkipAsync("browse-video"));
                var state = Services.GetRequiredService<HarvestSessionState>();
                var initialVersion = state.Version;
                state.NotifyExclusionsChanged();
                state.AssertVersionBumped(initialVersion);
            });
            Assert.DoesNotContain("Hidden (skipped / blocked)", reopened.Markup);
            Assert.Empty(reopened.FindAll("button[aria-label='Un-skip Browse title']"));
            Assert.Single(reopened.FindAll("input[aria-label='Select Browse title']"));
        }

        [Fact]
        public async Task Browse_ReopensWithoutBlockedBadgeAfterExternalUnblock()
        {
            var blocked = new MapBlockedStore();
            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("browse-video", "Browse title") }, blocked, new MapSiteIndexStore());
            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("button[aria-label='Block Browse title']").Click());
            blocked.Blocked.Add("browse-video");
            await cut.Find("button[aria-label='Confirm block Browse title']")
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            await cut.InvokeAsync(() => cut.Find("#showHiddenVideos").Change(true));
            Assert.Single(cut.FindAll("button[aria-label='Un-block Browse title']"));
            await cut.InvokeAsync(() => cut.Find("#showAllVideos").Change(true));
            Assert.Contains(">Blocked<", cut.Markup);

            var reopened = await ReopenHarvestAsync(cut, () =>
            {
                Assert.True(blocked.Blocked.Remove("browse-video"));
                var state = Services.GetRequiredService<HarvestSessionState>();
                var initialVersion = state.Version;
                state.NotifyExclusionsChanged();
                state.AssertVersionBumped(initialVersion);
                return Task.CompletedTask;
            });
            Assert.DoesNotContain("Hidden (skipped / blocked)", reopened.Markup);
            Assert.Empty(reopened.FindAll("button[aria-label='Un-block Browse title']"));
            Assert.DoesNotContain(">Blocked<", reopened.Markup);
            Assert.Single(reopened.FindAll("input[aria-label='Select Browse title']"));
        }

        [Fact]
        public async Task Harvest_BadgeRefreshCompletingAfterDisposalUpdatesSessionRow()
        {
            const string videoId = "browse-video";
            var runner = new HarvestJobRunner();
            var blocked = new MapBlockedStore();
            var index = new MapSiteIndexStore();
            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid(videoId, "Browse title") }, blocked, index, runner: runner);
            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Browse title']").Change(true));

            var session = Services.GetRequiredService<HarvestSessionState>();
            var row = Assert.Single(session.ChannelVideos);
            Assert.Equal(VideoStatus.NotHarvested, row.Status);

            var lookupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseLookup = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            blocked.BlockLookup = (_, token) =>
            {
                lookupStarted.TrySetResult();
                return releaseLookup.Task.WaitAsync(token);
            };

            var harvest = cut.FindAll("button")
                .Single(button => button.TextContent.Trim() == "Harvest Selected")
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            try
            {
                await lookupStarted.Task.WaitAsync(UiTimeout);
                Assert.True(runner.IsRunning);
                await DisposeComponentsAsync();
                index.Rows[videoId] = MakeIndexRow(videoId, "approved", null, false);
            }
            finally
            {
                releaseLookup.SetResult(false);
            }

            await harvest.WaitAsync(UiTimeout);

            Assert.Equal(VideoStatus.Approved, Assert.Single(session.ChannelVideos).Status);
        }

        [Fact]
        public async Task Browse_RefreshesBadgesAndSkippedRowsAfterRunnerCompletesWhileAway()
        {
            var runner = new HarvestJobRunner();
            var index = new MapSiteIndexStore();
            var skipped = new FakeSkippedVideoStore();
            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("browse-video", "Browse title"), Vid("skip-video", "Skipped title") },
                new MapBlockedStore(), index, skipped: skipped, runner: runner);
            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("#showAllVideos").Change(true));
            Assert.DoesNotContain(">Approved<", cut.Markup);
            Assert.Single(cut.FindAll("input[aria-label='Select Skipped title']"));

            var finish = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var job = runner.RunAsync(HarvestJobKind.Harvest, async _ =>
            {
                await finish.Task;
                index.Rows["browse-video"] = MakeIndexRow("browse-video", "approved", null, false);
                skipped.Seed("skip-video");
                return true;
            });

            var reopened = await ReopenHarvestAsync(cut, async () =>
            {
                finish.SetResult(true);
                await job;
            });

            Assert.Contains(">Approved<", reopened.Markup);
            Assert.Empty(reopened.FindAll("input[aria-label='Select Skipped title']"));
            var session = Services.GetRequiredService<HarvestSessionState>();
            Assert.Contains("skip-video", session.SkippedVideoIds);
            Assert.Equal(session.Version, session.BrowseVersion);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Browse_RevisitRefreshPreservesExclusionChange(bool initiallySkipped)
        {
            const string videoId = "browse-video";
            var blocked = new MapBlockedStore();
            var skipped = new FakeSkippedVideoStore();
            if (initiallySkipped)
            {
                skipped.Seed(videoId);
            }

            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid(videoId, "Browse title") }, blocked, new MapSiteIndexStore(), skipped: skipped);
            await BrowseChannelAsync(cut);
            if (initiallySkipped)
            {
                await cut.InvokeAsync(() => cut.Find("#showHiddenVideos").Change(true));
            }

            var session = Services.GetRequiredService<HarvestSessionState>();
            var previousBrowseVersion = session.BrowseVersion;
            cut.Dispose();
            session.NotifyExclusionsChanged();
            var refreshVersion = session.Version;
            Assert.NotEqual(previousBrowseVersion, refreshVersion);

            var lookupStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseLookup = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            blocked.BlockLookup = (_, token) =>
            {
                lookupStarted.TrySetResult();
                return releaseLookup.Task.WaitAsync(token);
            };

            var reopened = Render<Harvest>();
            var action = initiallySkipped
                ? "button[aria-label='Un-skip Browse title']"
                : "button[aria-label='Skip Browse title']";
            try
            {
                await lookupStarted.Task.WaitAsync(UiTimeout);
                // Let the Un-skip handler resolve its own badge while the revisit lookup stays parked.
                blocked.BlockLookup = null;
                await reopened.Find(action)
                    .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs())
                    .WaitAsync(UiTimeout);

                Assert.Equal(!initiallySkipped, session.SkippedVideoIds.Contains(videoId));
                Assert.NotEqual(refreshVersion, session.Version);
            }
            finally
            {
                releaseLookup.TrySetResult(false);
            }

            WaitForPageReady(reopened);
            Assert.Equal(!initiallySkipped, session.SkippedVideoIds.Contains(videoId));
            Assert.Empty(reopened.FindAll(action));
            Assert.Equal(previousBrowseVersion, session.BrowseVersion);
            Assert.NotEqual(session.Version, session.BrowseVersion);
        }

        [Fact]
        public async Task Browse_ReopenRefreshesAllChannelBadgesAndMapsQueuedDuplicate()
        {
            var index = new MapSiteIndexStore();
            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("distilled-video", "Distilled title"), Vid("approved-video", "Approved title") },
                new MapBlockedStore(), index);
            await BrowseChannelAsync(cut);

            var session = Services.GetRequiredService<HarvestSessionState>();
            Assert.All(session.ChannelVideos, row => Assert.Equal(VideoStatus.NotHarvested, row.Status));
            var queueRow = new VideoViewModel(
                "distilled-video", "https://youtu.be/distilled-video", "Queued title", null, VideoStatus.NotHarvested);
            session.QueueVideos.Add(queueRow);

            await ReopenHarvestAfterExclusionsChangedAsync(cut, () =>
            {
                index.Rows["distilled-video"] = MakeIndexRow("distilled-video", "pending", null, false);
                index.Rows["approved-video"] = MakeIndexRow("approved-video", "approved", null, false);
            });

            Assert.Equal(
                new[] { ("distilled-video", VideoStatus.Distilled), ("approved-video", VideoStatus.Approved) },
                session.ChannelVideos.Select(row => (row.VideoId, row.Status)));
            Assert.Equal(VideoStatus.Duplicate, queueRow.Status);
        }

        [Fact]
        public async Task Browse_ReopensAndRetriesAfterFailedBadgeRefresh()
        {
            var failedLookups = new List<string>();
            var blocked = new MapBlockedStore();
            var index = new MapSiteIndexStore();
            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("browse-video", "Browse title") }, blocked, index);
            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("#showAllVideos").Change(true));
            Assert.DoesNotContain(">Approved<", cut.Markup);

            var failedVisit = await ReopenHarvestAfterExclusionsChangedAsync(cut, () =>
            {
                blocked.BlockLookup = (videoId, _) =>
                {
                    failedLookups.Add(videoId);
                    return Task.FromException<bool>(new InvalidOperationException("Badge store unavailable."));
                };
            });
            Assert.Equal("browse-video", Assert.Single(failedLookups));
            Assert.DoesNotContain(">Approved<", failedVisit.Markup);

            blocked.BlockLookup = null;
            index.Rows["browse-video"] = MakeIndexRow("browse-video", "approved", null, false);
            var reopened = await ReopenHarvestAsync(failedVisit);
            Assert.Contains(">Approved<", reopened.Markup);
        }

        [Fact]
        public async Task Browse_ReopensWithSelectionWhenEligibilityIsUnchanged()
        {
            var badgeLookups = 0;
            var blocked = new MapBlockedStore
            {
                BlockLookup = (_, _) =>
                {
                    badgeLookups++;
                    return Task.FromResult(false);
                },
            };
            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("browse-video", "Browse title") }, blocked, new MapSiteIndexStore());
            await BrowseChannelAsync(cut);
            const string selection = "input[aria-label='Select Browse title']";
            await cut.InvokeAsync(() => cut.Find(selection).Change(true));
            Assert.True(cut.Find(selection).HasAttribute("checked"));

            var lookupsBeforeReopen = badgeLookups;
            var reopened = await ReopenHarvestAsync(cut);
            Assert.True(reopened.Find(selection).HasAttribute("checked"));
            Assert.Equal(lookupsBeforeReopen, badgeLookups);
        }

        [Fact]
        public async Task Harvest_ReopensWithPageLogAfterExternalUnskip()
        {
            const string runnerLine = "Completed harvest runner output";
            const string pageLine = "Could not block the browse video.";
            const string logPane = "pre[role='log']";
            var runner = new HarvestJobRunner();
            var skipped = new FakeSkippedVideoStore();
            skipped.Seed("skipped-video");
            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("browse-video", "Browse title") }, new MapBlockedStore(), new MapSiteIndexStore(),
                cannedBlock: new ContentMaintenanceResult { Success = false, Message = pageLine },
                skipped: skipped, runner: runner);
            await BrowseChannelAsync(cut);

            var state = Services.GetRequiredService<HarvestSessionState>();
            await cut.InvokeAsync(() => runner.RunAsync(HarvestJobKind.Harvest, _ =>
            {
                runner.AppendLog(runnerLine);
                return Task.FromResult(true);
            }));
            Assert.Equal(runnerLine, cut.Find(logPane).TextContent);
            Assert.Equal(state.LastCompletedVersion, state.ObservedLogVersion);

            await cut.InvokeAsync(() => cut.Find("button[aria-label='Block Browse title']").Click());
            await cut.Find("button[aria-label='Confirm block Browse title']")
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            var displayedLog = cut.Find(logPane).TextContent;
            Assert.Contains(pageLine, displayedLog);
            Assert.Equal(runnerLine, Assert.Single(runner.Log));

            var reopened = await ReopenHarvestAsync(cut, async () =>
            {
                var initialVersion = state.Version;
                var exclusions = Services.GetRequiredService<VideoExclusionCoordinator>();
                Assert.True(await exclusions.UnskipVideoAsync("skipped-video"));
                state.AssertVersionBumped(initialVersion);
            });

            Assert.Equal(displayedLog, reopened.Find(logPane).TextContent);
        }

        [Fact]
        public async Task Harvest_ReopensWithBrowseQueueLogsAndCompletedResults()
        {
            const string queuedVideoId = "pasted12345";
            var distill = new RecordingDistillOrchestrator
            {
                Pending = new[] { Pending("browse-video") },
                LiveResult = new DistillResult { Success = true, VideosDistilled = 1 },
                ProgressLine = "distill progress",
            };
            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("browse-video", "Retained browse result") }, new MapBlockedStore(), new MapSiteIndexStore(),
                byIds: new[] { Vid(queuedVideoId, "Retained paste queue row") }, distill: distill);

            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("#pasteQueue").Change($"https://youtu.be/{queuedVideoId}"));
            await cut.FindAll("button")
                .Single(button => button.TextContent.Trim() == "Add to Queue")
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Retained browse result']").Change(true));
            await cut.FindAll("button")
                .Single(button => button.TextContent.Trim() == "Harvest Selected")
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Retained browse result']").Change(false));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select browse-video']").Change(true));
            await cut.FindAll("button")
                .Single(button => button.TextContent.Trim() == "Run Distill")
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            AssertRestoredContent(cut);
            cut.Dispose();

            var reopened = Render<Harvest>();
            WaitForPageReady(reopened);
            AssertRestoredContent(reopened);

            static void AssertRestoredContent(IRenderedComponent<Harvest> page)
            {
                Assert.Contains("Retained browse result", page.Markup);
                Assert.Contains("Retained paste queue row", page.Markup);
                Assert.Contains("harvest progress", page.Markup);
                Assert.Contains("distill progress", page.Markup);
                Assert.Contains("1 transcript from captions", page.Markup);
                Assert.Contains("Distill complete", page.Markup);
            }
        }

        [Fact]
        public async Task PendingDistill_SharesRowsAndSelectionAcrossPageInstances()
        {
            var distill = new RecordingDistillOrchestrator
            {
                Pending = new[] { Pending("selected-video"), Pending("other-video") },
            };
            var (cut, _) = RenderPending(distill);

            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select selected-video']").Change(true));
            Assert.True(cut.Find("input[aria-label='Select selected-video']").HasAttribute("checked"));

            cut.Dispose();
            distill.Pending = new[] { Pending("replacement-video") };
            var reopened = Render<Harvest>();
            WaitForPageReady(reopened);

            Assert.True(reopened.Find("input[aria-label='Select selected-video']").HasAttribute("checked"));
            Assert.False(reopened.Find("input[aria-label='Select other-video']").HasAttribute("checked"));
            Assert.Empty(reopened.FindAll("input[aria-label='Select replacement-video']"));
        }

        [Fact]
        public async Task PendingDistill_ReopensAfterRunnerCompletesWhilePageIsDisposed()
        {
            var runner = new HarvestJobRunner();
            var skipped = new FakeSkippedVideoStore();
            skipped.Seed("excluded-video");
            var distill = new RecordingDistillOrchestrator { Pending = new[] { Pending("cached-video") } };
            var (cut, _, _, _) = RenderHarvest(
                Array.Empty<YouTubeChannelVideo>(), new MapBlockedStore(), new MapSiteIndexStore(),
                distill: distill, skipped: skipped, runner: runner);
            Assert.Single(cut.FindAll("input[aria-label='Select cached-video']"));

            var finish = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var job = runner.RunAsync(HarvestJobKind.Harvest, async _ =>
            {
                await finish.Task;
                runner.AppendLog("Completed while away");
                return true;
            });
            cut.Dispose();
            distill.Pending = new[] { Pending("new-video"), Pending("excluded-video") };
            finish.SetResult(true);
            await job;

            var reopened = Render<Harvest>();
            WaitForPageReady(reopened);
            Assert.Single(reopened.FindAll("input[aria-label='Select new-video']"));
            Assert.Empty(reopened.FindAll("input[aria-label='Select cached-video']"));
            Assert.Empty(reopened.FindAll("input[aria-label='Select excluded-video']"));
            Assert.Contains("Completed while away", reopened.Markup);
        }

        [Fact]
        public async Task PendingDistill_ReopensAndRetriesAfterFailedStaleLoad()
        {
            const string failure = "Pending-distill store unavailable.";
            var distill = new RecordingDistillOrchestrator { Pending = new[] { Pending("cached-video") } };
            var (cut, _) = RenderPending(distill);
            Assert.Single(cut.FindAll("input[aria-label='Select cached-video']"));

            var failedVisit = await ReopenHarvestAfterExclusionsChangedAsync(cut, () =>
            {
                distill.PendingLoader = _ =>
                    Task.FromException<IReadOnlyList<PendingDistillVideo>>(new InvalidOperationException(failure));
            });
            Assert.Contains(failure, failedVisit.Markup);
            Assert.Single(failedVisit.FindAll("input[aria-label='Select cached-video']"));

            distill.PendingLoader = null;
            distill.Pending = new[] { Pending("recovered-video") };
            var reopened = await ReopenHarvestAsync(failedVisit);
            Assert.Single(reopened.FindAll("input[aria-label='Select recovered-video']"));
            Assert.Empty(reopened.FindAll("input[aria-label='Select cached-video']"));
        }

        [Fact]
        public async Task PendingDistill_DisposedPageCannotOverwriteRestoredRows()
        {
            var distill = new RecordingDistillOrchestrator { Pending = new[] { Pending("retained-video") } };
            var (cut, _) = RenderPending(distill);
            var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<IReadOnlyList<PendingDistillVideo>>(TaskCreationOptions.RunContinuationsAsynchronously);
            distill.PendingLoader = cancellationToken =>
            {
                started.SetResult(cancellationToken);
                return release.Task;
            };

            var reload = cut.FindAll("button")
                .Single(b => b.TextContent.Contains("Load harvested (pending distill)", StringComparison.Ordinal))
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            try
            {
                var token = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await DisposeComponentsAsync();
                Assert.True(token.IsCancellationRequested);

                var reopened = Render<Harvest>();
                WaitForPageReady(reopened);
                release.SetResult(new[] { Pending("stale-video") });
                await reload.WaitAsync(TimeSpan.FromSeconds(5));
                await reopened.InvokeAsync(() => reopened.Find("input[aria-label='Select retained-video']").Change(true));

                Assert.Single(reopened.FindAll("input[aria-label='Select retained-video']"));
                Assert.Empty(reopened.FindAll("input[aria-label='Select stale-video']"));
            }
            finally
            {
                release.TrySetResult(Array.Empty<PendingDistillVideo>());
            }
        }

        [Fact]
        public async Task PendingDistill_LabelCountsSelectedVideos()
        {
            var distill = new RecordingDistillOrchestrator
            {
                Pending = new[] { Pending("first-video"), Pending("second-video") },
            };
            var (cut, _) = RenderPending(distill);

            Assert.Contains("Videos selected to distill: 0", cut.Markup);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select first-video']").Change(true));
            Assert.Contains("Videos selected to distill: 1", cut.Markup);
        }

        private (IRenderedComponent<Harvest> Cut, FakeContentKbOrchestrator Maint) RenderPending(
            RecordingDistillOrchestrator distill,
            MapBlockedStore? blocked = null,
            FakeSkippedVideoStore? skipped = null,
            ContentMaintenanceResult? cannedBlock = null)
        {
            var (cut, maint, _, _) = RenderHarvest(
                Array.Empty<YouTubeChannelVideo>(), blocked ?? new MapBlockedStore(), new MapSiteIndexStore(),
                cannedBlock: cannedBlock, distill: distill, skipped: skipped);
            return (cut, maint);
        }

        private static Task ReloadPendingDistillAsync(IRenderedComponent<Harvest> cut) =>
            cut.InvokeAsync(() => cut.FindAll("button")
                .Single(b => b.TextContent.Contains("Load harvested (pending distill)", StringComparison.Ordinal))
                .Click());

        [Fact]
        public void PendingDistill_LoadButton_IsPrimaryEmphasis()
        {
            // The loader is the sole required action in the Distill section — it must carry
            // primary emphasis (btn-primary), not the low-emphasis outline-secondary style.
            var (cut, _, _, _) = RenderHarvest(
                Array.Empty<YouTubeChannelVideo>(),
                new MapBlockedStore(),
                new MapSiteIndexStore());

            cut.WaitForAssertion(() =>
            {
                var button = cut.FindAll("button")
                    .First(b => b.TextContent.Contains("Load harvested", StringComparison.Ordinal));
                var css = button.GetAttribute("class") ?? string.Empty;
                Assert.Contains("btn-primary", css);
                Assert.DoesNotContain("btn-outline-secondary", css);
            });
        }

        [Fact]
        public async Task OneClick_RefreshesPendingList_AndClearsInFlight_WithoutNavigation()
        {
            // Regression: the post-distill LoadPendingDistillAsync ran while _operationInFlight was
            // still true, so its in-flight guard no-op'd — distilled videos lingered in the pending
            // list and the spinner stayed until a manual navigate-away/back. The refresh now runs in
            // the finally after the flag clears.
            var distill = new RecordingDistillOrchestrator
            {
                Pending = new[] { Pending("v1") },
                LiveResult = new DistillResult
                {
                    Success = true,
                    VideosDistilled = 1,
                    DistilledVideos = new[] { Distilled("v1", 6) },
                },
            };

            var (cut, _, _, _) = RenderHarvest(new[] { Vid("v1", "Vid 1") }, new MapBlockedStore(), new MapSiteIndexStore(), distill: distill);

            // Auto-load on init shows v1 in the pending-distill list.
            cut.WaitForAssertion(() => Assert.Contains("Select v1", cut.Markup), UiTimeout);

            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Vid 1']").Change(true));
            await ClickOneClickAsync(cut);

            cut.WaitForAssertion(() =>
            {
                // v1 distilled → dropped from the pending list without navigating away and back.
                Assert.DoesNotContain("Select v1", cut.Markup);
                // In-flight state cleared: the Cancel button (shown only while _operationInFlight) is gone.
                Assert.DoesNotContain("Cancel Harvest", cut.Markup);
            }, UiTimeout);
        }

        [Fact]
        public async Task ShowHidden_RevealsSkippedVideo_UnskipRestoresIt()
        {
            var skipped = new FakeSkippedVideoStore();
            skipped.Seed("vSkip");

            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("vSkip", "Skipped One"), Vid("vNew", "New One") },
                new MapBlockedStore(),
                new MapSiteIndexStore(),
                skipped: skipped);

            await BrowseChannelAsync(cut);

            // Default: skipped video is hidden entirely.
            cut.WaitForAssertion(() => Assert.DoesNotContain("Skipped One", cut.Markup), UiTimeout);

            // Toggle Show hidden → it appears in the hidden panel with an Un-skip action.
            await cut.InvokeAsync(() => cut.Find("#showHiddenVideos").Change(true));
            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Skipped One", cut.Markup);
                cut.Find("button[aria-label='Un-skip Skipped One']");
            });

            // Un-skip → row returns to the harvest list (now selectable), leaves the hidden panel.
            await cut.InvokeAsync(() => cut.Find("button[aria-label='Un-skip Skipped One']").Click());
            cut.WaitForAssertion(() =>
            {
                cut.Find("input[aria-label='Select Skipped One']");
                Assert.Empty(cut.FindAll("button[aria-label='Un-skip Skipped One']"));
            });
        }

        [Fact]
        public async Task ShowHidden_RevealsBlockedVideo_UnblockCallsOrchestrator()
        {
            var blocked = new MapBlockedStore();
            blocked.Blocked.Add("vBlk");

            var (cut, maint, _, _) = RenderHarvest(
                new[] { Vid("vBlk", "Blocked One") },
                blocked,
                new MapSiteIndexStore());

            await BrowseChannelAsync(cut);

            // Blocked is hidden from the default list; reveal it under Show hidden.
            await cut.InvokeAsync(() => cut.Find("#showHiddenVideos").Change(true));
            cut.WaitForAssertion(
                () =>
                {
                    Assert.Contains("Blocked One", cut.Markup);
                    cut.Find("button[aria-label='Un-block Blocked One']");
                },
                UiTimeout);

            // Simulate the store no longer blocking so the badge re-resolves after unblock.
            blocked.Blocked.Remove("vBlk");
            await cut.InvokeAsync(() => cut.Find("button[aria-label='Un-block Blocked One']").Click());
            cut.WaitForAssertion(() => Assert.Contains("vBlk", maint.UnblockCalls), UiTimeout);
        }

        private static async Task ClickOneClickAsync(IRenderedComponent<Harvest> cut)
        {
            await cut.InvokeAsync(() => cut.FindAll("button")
                .First(b => b.TextContent.Contains("Harvest + Auto-distill", StringComparison.Ordinal))
                .Click());
        }

        private static PendingDistillVideo Pending(string id, string? distillStatus = null) => new()
        {
            YoutubeVideoId = id,
            Title = id,
            VideoUrl = $"https://youtu.be/{id}",
            PublishedUtc = DateTimeOffset.UtcNow,
            DistillStatus = distillStatus,
        };

        private static DistilledVideoResult Distilled(string id, int clipCount) => new()
        {
            NaturalKeyType = "youtube",
            NaturalKeyValue = id,
            ClipCount = clipCount,
        };

        [Fact]
        public async Task HarvestPage_DefaultView_HidesHarvestedAndSkipped()
        {
            var index = new MapSiteIndexStore();
            index.Rows["vDist"] = MakeIndexRow("vDist", "pending", null, false);
            var skipped = new FakeSkippedVideoStore();
            skipped.Seed("vSkip");

            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("vNew", "New"), Vid("vDist", "Distilled"), Vid("vSkip", "Skipped") },
                new MapBlockedStore(),
                index,
                skipped: skipped);

            await BrowseChannelAsync(cut);

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("New", cut.Markup);
                Assert.DoesNotContain("Distilled", cut.Markup);
                Assert.DoesNotContain("Skipped", cut.Markup);
            }, UiTimeout);
        }

        [Fact]
        public async Task HarvestPage_ShowAll_RevealsHarvestedButNotSkipped()
        {
            var index = new MapSiteIndexStore();
            index.Rows["vDist"] = MakeIndexRow("vDist", "pending", null, false);
            var skipped = new FakeSkippedVideoStore();
            skipped.Seed("vSkip");

            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("vNew", "New"), Vid("vDist", "Distilled"), Vid("vSkip", "Skipped") },
                new MapBlockedStore(),
                index,
                skipped: skipped);

            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("#showAllVideos").Change(true));

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("New", cut.Markup);
                Assert.Contains("Distilled", cut.Markup);
                Assert.DoesNotContain("Skipped", cut.Markup);
            });
        }

        [Fact]
        public async Task HarvestPage_Skip_RemovesRowAndCallsStore()
        {
            var skipped = new FakeSkippedVideoStore();

            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("vA", "Alpha") },
                new MapBlockedStore(),
                new MapSiteIndexStore(),
                skipped: skipped);

            await BrowseChannelAsync(cut);
            cut.WaitForAssertion(() => Assert.Contains("Alpha", cut.Markup), UiTimeout);

            await cut.InvokeAsync(() => cut.Find("button[aria-label='Skip Alpha']").Click());

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("vA", skipped.AddCalls);
                Assert.DoesNotContain("Alpha", cut.Markup);
            });
        }

        [Fact]
        public async Task HarvestPage_SelectedThenHiddenByToggle_IsNotHarvested()
        {
            // Codex HIGH: a row selected in Show-all, then hidden by toggling back to the
            // unharvested-only default, must NOT be harvested.
            var index = new MapSiteIndexStore();
            index.Rows["vDist"] = MakeIndexRow("vDist", "pending", null, false);

            var (cut, _, harv, _) = RenderHarvest(
                new[] { Vid("vNew", "New"), Vid("vDist", "Distilled") },
                new MapBlockedStore(),
                index);

            await BrowseChannelAsync(cut);

            // Show all so the Distilled row is visible + selectable, then select both.
            await cut.InvokeAsync(() => cut.Find("#showAllVideos").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select New']").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Distilled']").Change(true));

            // Toggle back to default — the Distilled row is now hidden.
            await cut.InvokeAsync(() => cut.Find("#showAllVideos").Change(false));

            await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).Click());

            cut.WaitForAssertion(() =>
            {
                var allIds = harv.HarvestCalls.SelectMany(c => c ?? Array.Empty<string>()).ToList();
                Assert.Contains("vNew", allIds);
                Assert.DoesNotContain("vDist", allIds);
            }, UiTimeout);
        }

        [Fact]
        public async Task HarvestPage_HarvestSelected_SkipsSuppressedCreatorGroup()
        {
            var suppression = new FakeCreatorSuppressionStore();
            suppression.Suppressed.Add("suppressed-creator");
            var identities = new FakeCreatorIdentityResolver();
            identities.Identities["https://www.youtube.com/channel/UCsuppressed"] = new CreatorIdentity("suppressed-creator", [], [], []);
            var (cut, _, harv, _) = RenderHarvest(
                new[]
                {
                    Vid("suppressed-video", "Suppressed video", channelId: "UCsuppressed"),
                    Vid("allowed-video", "Allowed video", channelId: "UCallowed"),
                },
                new MapBlockedStore(),
                new MapSiteIndexStore(),
                suppressionStore: suppression,
                identityResolver: identities);

            await cut.InvokeAsync(() => cut.Find("#channelInput").Change("https://youtube.com/@paste"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.DoesNotContain("Fetching channel videos", cut.Markup), UiTimeout);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Suppressed video']").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Allowed video']").Change(true));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).Click());

            cut.WaitForAssertion(() =>
            {
                Assert.Contains(harv.HarvestCalls, call => call!.Contains("allowed-video"));
                Assert.DoesNotContain(harv.HarvestCalls, call => call!.Contains("suppressed-video"));
            }, UiTimeout);
        }

        [Fact]
        public async Task HarvestPage_HarvestSelected_BatchesSuppressionForThreeGroups()
        {
            var suppression = new FakeCreatorSuppressionStore();
            var identities = new FakeCreatorIdentityResolver();
            var (cut, _, harv, _) = RenderHarvest(
                new[]
                {
                    Vid("batch-one", "Batch one", channelId: "UCbatchone"),
                    Vid("batch-two", "Batch two", channelId: "UCbatchtwo"),
                    Vid("batch-three", "Batch three", channelId: "UCbatchthree"),
                },
                new MapBlockedStore(), new MapSiteIndexStore(), suppressionStore: suppression, identityResolver: identities);

            await cut.InvokeAsync(() => cut.Find("#channelInput").Change("https://youtube.com/@paste"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.DoesNotContain("Fetching channel videos", cut.Markup), UiTimeout);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Batch one']").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Batch two']").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Batch three']").Change(true));
            var listCallsBeforeHarvest = suppression.ListCalls;
            var resolveAsyncCallsBeforeHarvest = identities.ResolveAsyncCalls;
            var resolveManyCallsBeforeHarvest = identities.ResolveManyAsyncCalls;
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).Click());

            cut.WaitForAssertion(() => Assert.Equal(3, harv.HarvestCalls.SelectMany(call => call ?? []).Count()), UiTimeout);
            Assert.Equal(listCallsBeforeHarvest + 1, suppression.ListCalls);
            Assert.Equal(resolveAsyncCallsBeforeHarvest, identities.ResolveAsyncCalls);
            Assert.Equal(resolveManyCallsBeforeHarvest + 1, identities.ResolveManyAsyncCalls);
        }

        [Fact]
        public async Task HarvestPage_HarvestSelected_SkipsCreatorWhoseDisplayNameIsSuppressed()
        {
            var suppression = new FakeCreatorSuppressionStore();
            suppression.Suppressed.Add("blocked-display-name");
            var identities = new FakeCreatorIdentityResolver();
            var creators = new FakeCreatorSourceStore();
            creators.Seed(("blocked-display-name", "https://www.youtube.com/channel/UCdisplay"));
            identities.Identities["blocked-display-name"] = new CreatorIdentity("blocked-display-name", [], [], []);
            var (cut, _, harv, _) = RenderHarvest(
                new[] { Vid("display-video", "Display video", channelId: "UCdisplay") },
                new MapBlockedStore(), new MapSiteIndexStore(), creators: creators, suppressionStore: suppression, identityResolver: identities);

            await cut.InvokeAsync(() => cut.Find("#channelInput").Change("https://youtube.com/@paste"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.DoesNotContain("Fetching channel videos", cut.Markup), UiTimeout);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Display video']").Change(true));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).Click());

            cut.WaitForAssertion(() => Assert.DoesNotContain(harv.HarvestCalls, call => call?.Contains("display-video") == true), UiTimeout);
        }

        [Fact]
        public async Task HarvestPage_HarvestSelected_SkipsSuppressedPasteUrlGroupWithoutCreatorRef()
        {
            var suppression = new FakeCreatorSuppressionStore();
            suppression.Suppressed.Add("suppressed-creator");
            var identities = new FakeCreatorIdentityResolver();
            identities.Identities["https://www.youtube.com/channel/UCpaste"] = new CreatorIdentity("suppressed-creator", [], [], []);
            identities.Identities["https://www.youtube.com/channel/UCcontrol"] = new CreatorIdentity("control-creator", [], [], []);
            var (cut, _, harv, _) = RenderHarvest(
                new[]
                {
                    Vid("paste-video", "Paste video", channelId: "UCpaste"),
                    Vid("control-video", "Control video", channelId: "UCcontrol"),
                },
                new MapBlockedStore(), new MapSiteIndexStore(), suppressionStore: suppression, identityResolver: identities);

            await cut.InvokeAsync(() => cut.Find("#channelInput").Change("https://youtube.com/@paste"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.DoesNotContain("Fetching channel videos", cut.Markup), UiTimeout);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Paste video']").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Control video']").Change(true));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() =>
            {
                Assert.Contains(harv.HarvestCalls, call => call?.Contains("control-video") == true);
                Assert.DoesNotContain(harv.HarvestCalls, call => call?.Contains("paste-video") == true);
                Assert.Contains("1 suppressed creator group(s) skipped", cut.Markup, StringComparison.Ordinal);
            }, UiTimeout);
        }

        [Theory]
        [InlineData("first-display-name")]
        [InlineData("second-display-name")]
        public async Task HarvestPage_HarvestSelected_SuppressesEitherDisplayNameForSharedChannelUrl(string suppressedName)
        {
            var suppression = new FakeCreatorSuppressionStore();
            suppression.Suppressed.Add(suppressedName);
            var creators = new FakeCreatorSourceStore();
            creators.Seed(("first-display-name", "https://www.youtube.com/channel/UCpaste"),
                ("second-display-name", " HTTPS://WWW.YOUTUBE.COM/CHANNEL/UCPASTE "));
            var identities = new FakeCreatorIdentityResolver();
            identities.Identities[suppressedName] = new CreatorIdentity(suppressedName, [], [], []);
            identities.Identities["https://www.youtube.com/channel/UCcontrol"] = new CreatorIdentity("control-creator", [], [], []);
            var (cut, _, harv, _) = RenderHarvest(
                new[]
                {
                    Vid("paste-video", "Paste video", channelId: "UCpaste"),
                    Vid("control-video", "Control video", channelId: "UCcontrol"),
                },
                new MapBlockedStore(), new MapSiteIndexStore(), creators: creators, suppressionStore: suppression, identityResolver: identities);

            await cut.InvokeAsync(() => cut.Find("#channelInput").Change("https://youtube.com/@paste"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.DoesNotContain("Fetching channel videos", cut.Markup), UiTimeout);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Paste video']").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Control video']").Change(true));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() =>
            {
                Assert.Contains(harv.HarvestCalls, call => call?.Contains("control-video") == true);
                Assert.DoesNotContain(harv.HarvestCalls, call => call?.Contains("paste-video") == true);
                Assert.Contains("1 suppressed creator group(s) skipped", cut.Markup, StringComparison.Ordinal);
            }, UiTimeout);
        }

        [Fact]
        public async Task HarvestPage_HarvestSelected_SkipsChannelIdGroupWhenBrowseHandleIsSuppressed()
        {
            var suppression = new FakeCreatorSuppressionStore();
            suppression.Suppressed.Add("suppressed-creator");
            var identities = new FakeCreatorIdentityResolver();
            identities.Identities["https://youtube.com/@paste"] = new CreatorIdentity("suppressed-creator", [], [], []);
            var (cut, _, harv, _) = RenderHarvest(
                new[] { Vid("paste-video", "Paste video", channelId: "UCpaste") },
                new MapBlockedStore(), new MapSiteIndexStore(), suppressionStore: suppression, identityResolver: identities);

            await cut.InvokeAsync(() => cut.Find("#channelInput").Change("https://youtube.com/@paste"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.DoesNotContain("Fetching channel videos", cut.Markup), UiTimeout);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Paste video']").Change(true));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.True(cut.Markup.Contains("suppressed creator group(s)", StringComparison.Ordinal), cut.Markup), UiTimeout);
            Assert.Empty(harv.HarvestCalls);
        }

        [Fact]
        public async Task HarvestPage_HarvestSelected_LookalikePrimaryResolves_StillChecksBrowseSource()
        {
            var suppression = new FakeCreatorSuppressionStore();
            suppression.Suppressed.Add("suppressed-creator");
            var identities = new FakeCreatorIdentityResolver();
            identities.Identities["https://www.youtube.com/channel/\u03BCx"] = new CreatorIdentity("allowed-creator", [], [], []);
            identities.Identities["https://youtube.com/@paste"] = new CreatorIdentity("suppressed-creator", [], [], []);
            var (cut, _, harv, _) = RenderHarvest(
                new[] { Vid("paste-video", "Paste video", "https://www.youtube.com/channel/\u00B5x", "\u03BCx") },
                new MapBlockedStore(), new MapSiteIndexStore(), suppressionStore: suppression, identityResolver: identities);

            await cut.InvokeAsync(() => cut.Find("#channelInput").Change("https://youtube.com/@paste"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.DoesNotContain("Fetching channel videos", cut.Markup), UiTimeout);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Paste video']").Change(true));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.Contains("1 suppressed creator group(s) were skipped", cut.Markup, StringComparison.Ordinal), UiTimeout);
            Assert.Empty(harv.HarvestCalls);
        }

        [Fact]
        public async Task HarvestPage_HarvestSelected_DoesNotSuppressUnrelatedQueuedGroupAfterSuppressedBrowse()
        {
            var suppression = new FakeCreatorSuppressionStore();
            suppression.Suppressed.Add("suppressed-creator");
            var identities = new FakeCreatorIdentityResolver();
            identities.Identities["https://youtube.com/@paste"] = new CreatorIdentity("suppressed-creator", [], [], []);
            var (cut, _, harv, _) = RenderHarvest(
                new[] { Vid("paste-video", "Paste video", channelId: "UCpaste") },
                new MapBlockedStore(), new MapSiteIndexStore(),
                byIds: new[] { Vid("queued-video", "Queued video", channelId: "UCunrelated") },
                suppressionStore: suppression, identityResolver: identities);

            await cut.InvokeAsync(() => cut.Find("#channelInput").Change("https://youtube.com/@paste"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.DoesNotContain("Fetching channel videos", cut.Markup), UiTimeout);
            await cut.InvokeAsync(() => cut.Find("#pasteQueue").Change("https://youtu.be/queuedvideo"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Add to Queue", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.Contains("Queued video", cut.Markup), UiTimeout);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Paste video']").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Queued video']").Change(true));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).Click());

            cut.WaitForAssertion(() =>
            {
                Assert.Contains(harv.HarvestCalls, call => call?.Contains("queued-video") == true);
                Assert.DoesNotContain(harv.HarvestCalls, call => call?.Contains("paste-video") == true);
                Assert.Contains("1 suppressed creator group(s) skipped", cut.Markup, StringComparison.Ordinal);
            }, UiTimeout);
        }

        [Fact]
        public async Task HarvestPage_OneClick_AfterSuppressedRun_DoesNotReportStaleSkipCount()
        {
            var suppression = new FakeCreatorSuppressionStore();
            suppression.Suppressed.Add("suppressed-creator");
            var identities = new FakeCreatorIdentityResolver();
            identities.Identities["https://youtube.com/@paste"] = new CreatorIdentity("suppressed-creator", [], [], []);
            identities.Identities["https://www.youtube.com/channel/UCcontrol"] = new CreatorIdentity("normal-creator", [], [], []);
            var (cut, _, harv, _) = RenderHarvest(
                new[] { Vid("paste-video", "Paste video", channelId: "UCpaste"), Vid("control-video", "Control video", channelId: "UCcontrol") },
                new MapBlockedStore(), new MapSiteIndexStore(), suppressionStore: suppression, identityResolver: identities);

            await cut.InvokeAsync(() => cut.Find("#channelInput").Change("https://youtube.com/@paste"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.DoesNotContain("Fetching channel videos", cut.Markup), UiTimeout);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Paste video']").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Control video']").Change(true));
            await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() =>
            {
                Assert.Empty(harv.HarvestCalls);
                Assert.Contains("Nothing was harvested; 2 suppressed creator group(s) were skipped.", cut.Markup, StringComparison.Ordinal);
            }, UiTimeout);

            suppression.Suppressed.Clear();
            await ClickOneClickAsync(cut);
            cut.WaitForAssertion(() =>
            {
                Assert.True(harv.HarvestCalls.Count >= 1);
                var oneClickCalls = harv.HarvestCalls.SelectMany(call => call ?? []).ToList();
                Assert.Contains("paste-video", oneClickCalls);
                Assert.Contains("control-video", oneClickCalls);
            }, UiTimeout);
            cut.WaitForAssertion(() => Assert.Contains("Harvest + Auto-distill complete", cut.Markup, StringComparison.Ordinal), UiTimeout);
            Assert.DoesNotContain("suppressed creator group", cut.Markup, StringComparison.Ordinal);
        }

        [Fact]
        public async Task HarvestPage_Reconnect_WhileSuppressionBlocked_ReseedsLiveLog()
        {
            var runner = new HarvestJobRunner();
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var running = runner.RunAsync(HarvestJobKind.Harvest, async cancellationToken =>
            {
                await release.Task.WaitAsync(cancellationToken);
                return 0;
            });
            await Task.Yield();
            runner.AppendLog("reconnect blocked log line");
            var (cut, _, _, _) = RenderHarvest(
                Array.Empty<YouTubeChannelVideo>(), new MapBlockedStore(), new MapSiteIndexStore(),
                runner: runner, suppressionStore: new ThrowingCreatorSuppressionStore());
            cut.WaitForAssertion(() => Assert.Contains("suppression data is unavailable", cut.Markup, StringComparison.OrdinalIgnoreCase), UiTimeout);
            cut.WaitForAssertion(() => Assert.Contains("reconnect blocked log line", cut.Markup, StringComparison.Ordinal), UiTimeout);
            release.TrySetResult(true);
            await running;
        }

        [Fact]
        public async Task HarvestPage_OneClick_Metered_MentionsSuppressedSkip()
        {
            var suppression = new FakeCreatorSuppressionStore();
            suppression.Suppressed.Add("suppressed-creator");
            var identities = new FakeCreatorIdentityResolver();
            identities.Identities["https://youtube.com/@paste"] = new CreatorIdentity("suppressed-creator", [], [], []);
            identities.Identities["https://www.youtube.com/channel/UCcontrol"] = new CreatorIdentity("normal-creator", [], [], []);
            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("paste-video", "Paste video", channelId: "UCpaste"), Vid("control-video", "Control video", channelId: "UCcontrol") },
                new MapBlockedStore(), new MapSiteIndexStore(), isSubscriptionProvider: false,
                suppressionStore: suppression, identityResolver: identities);

            WaitForPageReady(cut);
            await cut.InvokeAsync(() => cut.Find("#channelInput").Change("https://youtube.com/@paste"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => cut.Find("input[aria-label='Select Paste video']"), UiTimeout);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Paste video']").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Control video']").Change(true));
            await ClickOneClickAsync(cut);
            cut.WaitForAssertion(() => Assert.Contains("Nothing was harvested; 2 suppressed creator group(s) were skipped.", cut.Markup, StringComparison.Ordinal), UiTimeout);
            Assert.Contains("Harvest did not complete; 2 suppressed creator group(s) skipped", cut.Markup, StringComparison.Ordinal);
        }

        [Fact]
        public async Task HarvestPage_OneClick_Metered_HarvestSucceeds_MentionsSuppressedSkip()
        {
            var suppression = new FakeCreatorSuppressionStore();
            suppression.Suppressed.Add("suppressed-creator");
            var identities = new FakeCreatorIdentityResolver();
            identities.Identities["https://www.youtube.com/channel/UCsuppressed"] = new CreatorIdentity("suppressed-creator", [], [], []);
            var (cut, _, harv, _) = RenderHarvest(
                new[] { Vid("suppressed-video", "Suppressed video", channelId: "UCsuppressed"), Vid("control-video", "Control video", channelId: "UCcontrol") },
                new MapBlockedStore(), new MapSiteIndexStore(), isSubscriptionProvider: false,
                suppressionStore: suppression, identityResolver: identities);

            await cut.InvokeAsync(() => cut.Find("#channelInput").Change("https://youtube.com/@paste"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => cut.Find("input[aria-label='Select Suppressed video']"), UiTimeout);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Suppressed video']").Change(true));
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Control video']").Change(true));
            await ClickOneClickAsync(cut);

            cut.WaitForAssertion(() => Assert.Contains("Harvest completed; 1 suppressed creator group(s) skipped", cut.Markup, StringComparison.Ordinal), UiTimeout);
            Assert.Single(harv.HarvestCalls);
            Assert.Equal(["control-video"], harv.HarvestCalls[0]);
        }

        [Fact]
        public async Task HarvestPage_HarvestSelected_FailsClosedWhenSuppressionStoreThrows()
        {
            var creators = new FakeCreatorSourceStore();
            creators.Seed(("Creator", "https://youtube.com/@creator"));
            var identities = new FakeCreatorIdentityResolver();
            identities.Identities["https://youtube.com/@creator"] = new CreatorIdentity("creator", [], [], []);
            var harv = new RecordingHarvestOrchestrator();

            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("creator-video", "Creator video") },
                new MapBlockedStore(),
                new MapSiteIndexStore(),
                creators: creators,
                harv: harv,
                suppressionStore: new ThrowingCreatorSuppressionStore(),
                identityResolver: identities);
            await cut.InvokeAsync(() => cut.Find("#channelInput").Change("https://youtube.com/@creator"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.DoesNotContain("Fetching channel videos", cut.Markup), UiTimeout);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Creator video']").Change(true));
            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Harvest is blocked because creator suppression data is unavailable.", cut.Markup);
                Assert.True(cut.FindAll("button").First(button => button.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).HasAttribute("disabled"));
                Assert.True(cut.FindAll("button").First(button => button.TextContent.Contains("Harvest + Auto-distill", StringComparison.Ordinal)).HasAttribute("disabled"));
            }, UiTimeout);
            Assert.Empty(harv.HarvestCalls);
        }

        [Fact]
        public async Task HarvestPage_HarvestSelected_ReadableSuppressionStore_EnablesHarvest()
        {
            var creators = new FakeCreatorSourceStore();
            creators.Seed(("Creator", "https://youtube.com/@creator"));
            var identities = new FakeCreatorIdentityResolver();
            identities.Identities["https://youtube.com/@creator"] = new CreatorIdentity("creator", [], [], []);
            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("creator-video", "Creator video") },
                new MapBlockedStore(),
                new MapSiteIndexStore(),
                creators: creators,
                suppressionStore: new FakeCreatorSuppressionStore(),
                identityResolver: identities);
            await cut.InvokeAsync(() => cut.Find("#channelInput").Change("https://youtube.com/@creator"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.DoesNotContain("Fetching channel videos", cut.Markup), UiTimeout);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Creator video']").Change(true));
            cut.WaitForAssertion(() =>
            {
                Assert.False(cut.FindAll("button").First(button => button.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).HasAttribute("disabled"));
                Assert.False(cut.FindAll("button").First(button => button.TextContent.Contains("Harvest + Auto-distill", StringComparison.Ordinal)).HasAttribute("disabled"));
            }, UiTimeout);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task HarvestPage_HarvestSelected_RefusesWhenPerGroupSuppressionReadThrows(bool creatorReadFails)
        {
            var creators = new FakeCreatorSourceStore();
            creators.Seed(("Creator", "https://youtube.com/@creator"));
            var identities = new FakeCreatorIdentityResolver();
            identities.Identities["https://youtube.com/@creator"] = new CreatorIdentity("creator", [], [], []);
            var harv = new RecordingHarvestOrchestrator();
            var suppression = new FakeCreatorSuppressionStore();
            var (cut, _, _, _) = RenderHarvest(new[] { Vid("creator-video", "Creator video") }, new MapBlockedStore(), new MapSiteIndexStore(), creators: creators, harv: harv, suppressionStore: suppression, identityResolver: identities);

            await cut.InvokeAsync(() => cut.Find("#creatorSelect").Change("https://youtube.com/@creator"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.DoesNotContain("Fetching channel videos", cut.Markup), UiTimeout);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Creator video']").Change(true));
            if (creatorReadFails)
            {
                creators.ReadException = new InvalidOperationException("Creator store unavailable.");
            }
            else
            {
                suppression.ReadException = new InvalidOperationException("Suppression store unavailable.");
            }
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Harvest refused because creator suppression data is unavailable.", cut.Markup);
                Assert.Empty(harv.HarvestCalls);
            }, UiTimeout);
        }

        [Theory]
        [InlineData("distinct display name")]
        [InlineData("https://youtube.com/@creator")]
        public async Task HarvestPage_SuppressionAliasMatchesDisplayNameOrChannelRef_SkipsCreatorWithoutSync(string alias)
        {
            var creators = new FakeCreatorSourceStore();
            creators.Seed(("Distinct Display Name", "https://youtube.com/@creator"));
            var suppression = new FakeCreatorSuppressionStore();
            var (cut, _, harv, _) = RenderHarvest(
                new[] { Vid("creator-video", "Creator video", "Distinct Display Name", "UCunrelated") },
                new MapBlockedStore(), new MapSiteIndexStore(), creators: creators, suppressionStore: suppression);

            await cut.InvokeAsync(() => cut.Find("#creatorSelect").Change("https://youtube.com/@creator"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.DoesNotContain("Fetching channel videos", cut.Markup), UiTimeout);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Creator video']").Change(true));

            // Add only the local alias after browsing; the harvest must re-read it without a sync service.
            await suppression.SuppressAsync("unrelated-slug", [alias], "Test", DateTimeOffset.UtcNow, null);
            var readsBeforeHarvest = suppression.ListCalls;
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Nothing was harvested; 1 suppressed creator group(s) were skipped.", cut.Markup);
                Assert.Empty(harv.HarvestCalls);
                Assert.True(suppression.ListCalls > readsBeforeHarvest);
            }, UiTimeout);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task HarvestPage_SuppressionAliasMatchesSavedOrManualBrowse_SkipsCreator(bool selectSavedCreator)
        {
            const string alias = "https://youtube.com/@example";
            var creators = new FakeCreatorSourceStore();
            creators.Seed(("Invented Creator", alias));
            var suppression = new FakeCreatorSuppressionStore();
            var (cut, _, harv, _) = RenderHarvest(
                new[] { Vid("example-video", "Example video", "Unrelated Channel", "UCunrelated") },
                new MapBlockedStore(), new MapSiteIndexStore(), creators: creators, suppressionStore: suppression);

            if (selectSavedCreator)
            {
                await cut.InvokeAsync(() => cut.Find("#creatorSelect").Change(alias));
            }
            else
            {
                await cut.InvokeAsync(() => cut.Find("#channelInput").Change(alias));
            }
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.DoesNotContain("Fetching channel videos", cut.Markup), UiTimeout);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Example video']").Change(true));
            await suppression.SuppressAsync("unrelated-slug", [alias], "Test", DateTimeOffset.UtcNow, null);
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Nothing was harvested; 1 suppressed creator group(s) were skipped.", cut.Markup);
                Assert.Empty(harv.HarvestCalls);
            }, UiTimeout);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task HarvestPage_SuppressionAliasMatchesOnlyOneProvenancePath_SkipsCreator(bool matchCreatorRef)
        {
            const string alias = "https://youtube.com/@example";
            var creators = new FakeCreatorSourceStore();
            creators.Seed(("Invented Creator", alias));
            var suppression = new FakeCreatorSuppressionStore();
            var (cut, _, harv, _) = RenderHarvest(
                new[] { Vid("example-video", "Example video", "Unrelated Channel", "UCunrelated") },
                new MapBlockedStore(), new MapSiteIndexStore(), creators: creators, suppressionStore: suppression);

            await cut.InvokeAsync(() => cut.Find("#creatorSelect").Change(alias));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.DoesNotContain("Fetching channel videos", cut.Markup), UiTimeout);
            await cut.InvokeAsync(() =>
            {
                // Isolate the two independently persisted provenance fields on the browsed row.
                // Why: no UI path produces a CreatorRef-only row, so edit the scoped row directly.
                var state = Services.GetRequiredService<HarvestSessionState>();
                var row = Assert.Single(state.ChannelVideos);
                Assert.Equal(alias, row.CreatorRef);
                Assert.Equal(alias, row.BrowseSource);
                if (matchCreatorRef)
                {
                    row.BrowseSource = null;
                }
                else
                {
                    row.CreatorRef = null;
                }
                cut.Find("input[aria-label='Select Example video']").Change(true);
            });
            await suppression.SuppressAsync("unrelated-slug", [alias], "Test", DateTimeOffset.UtcNow, null);
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Nothing was harvested; 1 suppressed creator group(s) were skipped.", cut.Markup);
                Assert.Empty(harv.HarvestCalls);
            }, UiTimeout);
        }

        [Fact]
        public async Task HarvestPage_HarvestSelected_ReadablePerGroupSuppressionStore_Harvests()
        {
            var creators = new FakeCreatorSourceStore();
            creators.Seed(("Creator", "https://youtube.com/@creator"));
            var identities = new FakeCreatorIdentityResolver();
            identities.Identities["https://youtube.com/@creator"] = new CreatorIdentity("creator", [], [], []);
            var harv = new RecordingHarvestOrchestrator();
            var (cut, _, _, _) = RenderHarvest(new[] { Vid("creator-video", "Creator video") }, new MapBlockedStore(), new MapSiteIndexStore(), creators: creators, harv: harv, suppressionStore: new FakeCreatorSuppressionStore(), identityResolver: identities);

            await cut.InvokeAsync(() => cut.Find("#creatorSelect").Change("https://youtube.com/@creator"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.DoesNotContain("Fetching channel videos", cut.Markup), UiTimeout);
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Creator video']").Change(true));
            await cut.InvokeAsync(() => cut.FindAll("button").First(button => button.TextContent.Contains("Harvest Selected", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.NotEmpty(harv.HarvestCalls), UiTimeout);
        }

        [Fact]
        public async Task HarvestPage_UnskippedVideo_ReappearsOnRebrowse()
        {
            // Codex LOW (HSEL-03 end-to-end): a skipped video is hidden from browse, and after
            // un-skip (as the Skipped page does) it reappears on re-browse.
            var skipped = new FakeSkippedVideoStore();
            skipped.Seed("vA");

            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("vA", "Alpha") },
                new MapBlockedStore(),
                new MapSiteIndexStore(),
                skipped: skipped);

            await BrowseChannelAsync(cut);
            cut.WaitForAssertion(() => Assert.DoesNotContain("Alpha", cut.Markup), UiTimeout);

            await skipped.RemoveSkipAsync("vA");

            await BrowseChannelAsync(cut);
            cut.WaitForAssertion(() => Assert.Contains("Alpha", cut.Markup), UiTimeout);
        }

        [Fact]
        public void HarvestPage_WithSavedCreators_ShowsDropdownAndKeepsUrlFallback()
        {
            var creators = new FakeCreatorSourceStore();
            creators.Seed(("Example Channel", "https://youtube.com/@ExampleChannel"));

            var (cut, _, _, _) = RenderHarvest(
                Array.Empty<YouTubeChannelVideo>(),
                new MapBlockedStore(),
                new MapSiteIndexStore(),
                creators: creators);

            cut.WaitForAssertion(() =>
            {
                // SRC-02: dropdown with the saved creator + the paste-URL fallback option.
                cut.Find("#creatorSelect");
                Assert.Contains("Example Channel", cut.Markup);
                Assert.Contains("paste a URL instead", cut.Markup);
                // The URL/handle input remains available as the one-off fallback.
                cut.Find("#channelInput");
            });
        }

        [Fact]
        public void HarvestPage_NoSavedCreators_ShowsOnlyUrlInput()
        {
            var (cut, _, _, _) = RenderHarvest(
                Array.Empty<YouTubeChannelVideo>(),
                new MapBlockedStore(),
                new MapSiteIndexStore());

            cut.WaitForAssertion(() =>
            {
                cut.Find("#channelInput");
                Assert.Empty(cut.FindAll("#creatorSelect"));
            });
        }

        // ── SUI-05: creator filter tests ──────────────────────────────────────

        [Fact]
        public async Task Browse_ReopensWithPreviousResultsAfterDisposalMidBrowse()
        {
            var blocked = new MapBlockedStore();
            var (cut, _, _, lister) = RenderHarvest(
                new[] { Vid("original-video", "Original result", "Alice") }, blocked, new MapSiteIndexStore());
            await BrowseChannelAsync(cut);
            Assert.Contains("Original result", cut.Markup);

            var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            blocked.BlockLookup = (videoId, token) =>
            {
                if (videoId == "second-video")
                {
                    started.SetResult(token);
                    return release.Task;
                }

                return Task.FromResult(false);
            };
            lister.RecentResult = new[]
            {
                Vid("first-video", "Partial replacement", "Bob"),
                Vid("second-video", "Unresolved replacement", "Bob"),
            };
            var browse = cut.FindAll("button")
                .First(button => button.TextContent.Contains("Browse", StringComparison.Ordinal))
                .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            try
            {
                var token = await started.Task.WaitAsync(UiTimeout);
                Assert.True(token.CanBeCanceled);
                Assert.False(token.IsCancellationRequested);

                // Why: invoke the page's disposal directly while the browse event is still in flight.
                await cut.InvokeAsync(cut.Instance.Dispose);
                Assert.True(token.IsCancellationRequested);
                await DisposeComponentsAsync();

                var reopened = RenderReadyHarvest();
                release.SetResult(false);
                await browse.WaitAsync(UiTimeout);

                Assert.Contains("Original result", reopened.Markup);
                Assert.DoesNotContain("Partial replacement", reopened.Markup);
                Assert.DoesNotContain("Unresolved replacement", reopened.Markup);
            }
            finally
            {
                release.TrySetResult(false);
            }
        }

        [Fact]
        public async Task CreatorFilter_NarrowsBrowseRows_ToSelectedCreator()
        {
            // Browsed rows span two creators; filter to "Alice" shows only Alice's video.
            var (cut, _, _, _) = RenderHarvest(
                new[]
                {
                    Vid("v1", "Alpha", "Alice"),
                    Vid("v2", "Beta", "Bob"),
                },
                new MapBlockedStore(),
                new MapSiteIndexStore());

            await BrowseChannelAsync(cut);

            cut.WaitForAssertion(
                () =>
                {
                    // Both rows visible and a creator filter dropdown rendered.
                    Assert.Contains("Alpha", cut.Markup);
                    Assert.Contains("Beta", cut.Markup);
                    cut.Find("#browseCreatorFilter");
                },
                UiTimeout);

            // Select "Alice" from the filter.
            await cut.InvokeAsync(() => cut.Find("#browseCreatorFilter").Change("Alice"));

            cut.WaitForAssertion(
                () =>
                {
                    Assert.Contains("Alpha", cut.Markup);
                    Assert.DoesNotContain("Beta", cut.Markup);
                },
                UiTimeout);
        }

        [Fact]
        public async Task CreatorFilter_AllCreators_ShowsAllRows()
        {
            // After narrowing to a creator, switching back to "All creators" restores all rows.
            var (cut, _, _, _) = RenderHarvest(
                new[]
                {
                    Vid("v1", "Alpha", "Alice"),
                    Vid("v2", "Beta", "Bob"),
                },
                new MapBlockedStore(),
                new MapSiteIndexStore());

            await BrowseChannelAsync(cut);
            await cut.InvokeAsync(() => cut.Find("#browseCreatorFilter").Change("Alice"));
            cut.WaitForAssertion(() => Assert.DoesNotContain("Beta", cut.Markup));

            // Reset to "All creators" (empty string).
            await cut.InvokeAsync(() => cut.Find("#browseCreatorFilter").Change(string.Empty));

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Alpha", cut.Markup);
                Assert.Contains("Beta", cut.Markup);
            });
        }

        [Fact]
        public async Task CreatorFilter_ComposesWithUnharvestedDefault()
        {
            // Alice-NotHarvested and Alice-Distilled; filter to Alice + default (unharvested-only)
            // shows only Alice-NotHarvested. Bob-NotHarvested is hidden by the creator filter.
            var index = new MapSiteIndexStore();
            index.Rows["vAliceDist"] = MakeIndexRow("vAliceDist", "pending", null, false);

            var (cut, _, _, _) = RenderHarvest(
                new[]
                {
                    Vid("vAliceNew", "Alice-NotHarvested", "Alice"),
                    Vid("vAliceDist", "Alice-Distilled", "Alice"),
                    Vid("vBobNew", "Bob-NotHarvested", "Bob"),
                },
                new MapBlockedStore(),
                index);

            await BrowseChannelAsync(cut);

            // Default: only NotHarvested rows visible.
            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Alice-NotHarvested", cut.Markup);
                Assert.DoesNotContain("Alice-Distilled", cut.Markup);
                Assert.Contains("Bob-NotHarvested", cut.Markup);
            }, UiTimeout);

            // Apply creator filter "Alice" — only Alice-NotHarvested remains.
            await cut.InvokeAsync(() => cut.Find("#browseCreatorFilter").Change("Alice"));

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Alice-NotHarvested", cut.Markup);
                Assert.DoesNotContain("Alice-Distilled", cut.Markup);
                Assert.DoesNotContain("Bob-NotHarvested", cut.Markup);
            });
        }

        [Fact]
        public async Task CreatorFilter_ComposesWithSkipExclusion()
        {
            // A skipped video from Alice must not appear even if the creator filter is "Alice".
            // Include a Bob video so two distinct creators exist → the filter dropdown is rendered.
            var skipped = new FakeSkippedVideoStore();
            skipped.Seed("vAliceSkip");

            var (cut, _, _, _) = RenderHarvest(
                new[]
                {
                    Vid("vAliceNew", "Alice-New", "Alice"),
                    Vid("vAliceSkip", "Alice-Skipped", "Alice"),
                    Vid("vBobNew", "Bob-New", "Bob"),
                },
                new MapBlockedStore(),
                new MapSiteIndexStore(),
                skipped: skipped);

            await BrowseChannelAsync(cut);

            // The filter dropdown is rendered because Alice+Bob = 2 distinct creators.
            cut.WaitForAssertion(() => cut.Find("#browseCreatorFilter"), UiTimeout);

            await cut.InvokeAsync(() => cut.Find("#browseCreatorFilter").Change("Alice"));

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Alice-New", cut.Markup);
                // Skip exclusion is unconditional — skipped rows never appear even under Alice filter.
                Assert.DoesNotContain("Alice-Skipped", cut.Markup);
                // Bob's row is hidden by the creator filter.
                Assert.DoesNotContain("Bob-New", cut.Markup);
            });
        }

        [Fact]
        public async Task CreatorFilter_SelectUnderA_ThenFilterToB_IsNotHarvested()
        {
            // Codex LOW (T-62-03): select v1 (Alice) with no filter, then switch filter to Bob
            // → v1 is hidden → harvest must NOT include v1 (only visible rows are harvestable).
            var (cut, _, harv, _) = RenderHarvest(
                new[]
                {
                    Vid("v1", "Alice-Video", "Alice"),
                    Vid("v2", "Bob-Video", "Bob"),
                },
                new MapBlockedStore(),
                new MapSiteIndexStore());

            await BrowseChannelAsync(cut);
            cut.WaitForAssertion(() => Assert.Contains("Alice-Video", cut.Markup), UiTimeout);

            // Select Alice's video (both creators visible, no filter yet).
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Alice-Video']").Change(true));

            // Switch filter to Bob — Alice-Video is now hidden.
            await cut.InvokeAsync(() => cut.Find("#browseCreatorFilter").Change("Bob"));

            cut.WaitForAssertion(() =>
            {
                Assert.DoesNotContain("Alice-Video", cut.Markup);
                Assert.Contains("Bob-Video", cut.Markup);
            });

            // Select Bob as well so the click produces a harvest call while Alice remains hidden.
            await cut.InvokeAsync(() => cut.Find("input[aria-label='Select Bob-Video']").Change(true));

            // Harvest: only Bob's visible row can be harvested.
            await cut.InvokeAsync(() => cut.FindAll("button")
                .First(b => b.TextContent.Contains("Harvest Selected", StringComparison.Ordinal))
                .Click());

            cut.WaitForAssertion(() =>
            {
                var harvestedIds = Assert.Single(harv.HarvestCalls);
                Assert.NotNull(harvestedIds);
                Assert.Contains("v2", harvestedIds);
                Assert.DoesNotContain("v1", harvestedIds);
            });
        }

        [Fact]
        public async Task CreatorFilter_SingleCreator_DoesNotRenderDropdown()
        {
            // When all browsed rows belong to one creator, the filter dropdown is not shown
            // (no value in filtering when there's nothing to filter by).
            var (cut, _, _, _) = RenderHarvest(
                new[]
                {
                    Vid("v1", "Alpha", "Alice"),
                    Vid("v2", "Beta", "Alice"),
                },
                new MapBlockedStore(),
                new MapSiteIndexStore());

            await BrowseChannelAsync(cut);

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Alpha", cut.Markup);
                Assert.Empty(cut.FindAll("#browseCreatorFilter"));
            }, UiTimeout);
        }

        // ── F-03: thumbnails carry a meaningful alternative text ──

        [Fact]
        public async Task ChannelBrowseThumbnail_AltNamesTheVideo()
        {
            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("v1", "Sultai Cavern Deep Dive") },
                new MapBlockedStore(),
                new MapSiteIndexStore());

            await BrowseChannelAsync(cut);

            cut.WaitForAssertion(() =>
            {
                var thumb = cut.Find("img[src*='img.youtube.com']");
                Assert.Equal("Sultai Cavern Deep Dive thumbnail", thumb.GetAttribute("alt"));
            }, UiTimeout);
        }

        [Fact]
        public async Task NoThumbnailDeclaresItselfDecorative()
        {
            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("v1", "Sultai Cavern Deep Dive") },
                new MapBlockedStore(),
                new MapSiteIndexStore());

            await BrowseChannelAsync(cut);

            cut.WaitForAssertion(() =>
            {
                Assert.NotEmpty(cut.FindAll("img[src*='img.youtube.com']"));
                Assert.Empty(cut.FindAll("img[alt='']"));
            }, UiTimeout);
        }

        // ── F-08: in-page section navigation ──

        [Fact]
        public void SectionNav_RendersFourJumpLinks()
        {
            var (cut, _, _, _) = RenderHarvest(
                Array.Empty<YouTubeChannelVideo>(),
                new MapBlockedStore(),
                new MapSiteIndexStore());

            cut.WaitForAssertion(() =>
            {
                var links = cut.FindAll("nav.harvest-section-nav a");
                Assert.Equal(4, links.Count);
                // Why: base href="/" makes a bare "#id" resolve to the site root.
                Assert.Equal(
                    new[] { "harvest#harvest-browse", "harvest#harvest-queue", "harvest#harvest-run", "harvest#harvest-distill" },
                    links.Select(l => l.GetAttribute("href")).ToArray());
            });
        }

        [Fact]
        public void EverySectionNavTarget_ExistsOnThePage()
        {
            var (cut, _, _, _) = RenderHarvest(
                Array.Empty<YouTubeChannelVideo>(),
                new MapBlockedStore(),
                new MapSiteIndexStore());

            cut.WaitForAssertion(() =>
            {
                cut.Find("#harvest-browse");
                cut.Find("#harvest-queue");
                cut.Find("#harvest-run");
                cut.Find("#harvest-distill");
            });
        }

        [Fact]
        public void SectionNavTargets_AreProgrammaticallyFocusable()
        {
            var (cut, _, _, _) = RenderHarvest(
                Array.Empty<YouTubeChannelVideo>(),
                new MapBlockedStore(),
                new MapSiteIndexStore());

            cut.WaitForAssertion(() =>
            {
                foreach (var id in new[] { "harvest-browse", "harvest-queue", "harvest-run", "harvest-distill" })
                {
                    Assert.Equal("-1", cut.Find($"#{id}").GetAttribute("tabindex"));
                }
            });
        }

        // ── F-10: in-table actions opt out of the touch floor ──

        [Fact]
        public async Task TableActionButtons_CarryTheCompactClass()
        {
            var (cut, _, _, _) = RenderHarvest(
                new[] { Vid("v1", "Sultai Cavern Deep Dive") },
                new MapBlockedStore(),
                new MapSiteIndexStore());

            await BrowseChannelAsync(cut);

            cut.WaitForAssertion(() =>
            {
                var tableButtons = cut.FindAll("td button");
                Assert.NotEmpty(tableButtons);
                Assert.All(tableButtons, b => Assert.Contains("btn-table-action", b.ClassList));
            }, UiTimeout);
        }

        private (IRenderedComponent<Harvest> Cut, FakeContentKbOrchestrator Maint, RecordingHarvestOrchestrator Harv, StubLister Lister) RenderHarvest(
            IReadOnlyList<YouTubeChannelVideo> recent,
            MapBlockedStore blocked,
            MapSiteIndexStore index,
            ContentMaintenanceResult? cannedBlock = null,
            IReadOnlyList<YouTubeChannelVideo>? byIds = null,
            IDistillOrchestrator? distill = null,
            bool isSubscriptionProvider = true,
            FakeCreatorSourceStore? creators = null,
            FakeSkippedVideoStore? skipped = null,
            RecordingHarvestOrchestrator? harv = null,
            HarvestJobRunner? runner = null,
            ICreatorSuppressionStore? suppressionStore = null,
            FakeCreatorIdentityResolver? identityResolver = null)
        {
            JSInterop.Mode = JSRuntimeMode.Loose;

            var maint = new FakeContentKbOrchestrator();
            if (cannedBlock is not null)
            {
                maint.CannedMaintenanceResult = cannedBlock;
            }

            var harvestOrchestrator = harv ?? new RecordingHarvestOrchestrator();
            var lister = new StubLister
            {
                RecentResult = recent,
                ByIdsResult = byIds ?? Array.Empty<YouTubeChannelVideo>(),
            };
            var resolver = BuildResolver(blocked, index);
            var autoApproveSignal = new ClipCountAutoApproveSignal();
            var autoApproveSettingsStore = new AutoApproveSettingsStore(_autoApproveDir);
            var capOverride = new SessionCapOverride();
            var spendLedger = new StubLedger();
            var creatorStore = creators ?? new FakeCreatorSourceStore();
            var harvestRunner = runner ?? new HarvestJobRunner();

            Services.AddSingleton<IYouTubeChannelVideoLister>(lister);
            Services.AddSingleton<IHarvestOrchestrator>(harvestOrchestrator);
            Services.AddSingleton<IContentSourceManager>(new StubSourceManager());
            Services.AddSingleton<VideoStatusResolver>(resolver);
            Services.AddSingleton<IContentSiteIndexStore>(index);
            Services.AddSingleton<IAutoApproveSignal>(autoApproveSignal);
            Services.AddSingleton<IDistillOrchestrator>(distill ?? new RecordingDistillOrchestrator());
            Services.AddSingleton(new StudioDistillConfig(isSubscriptionProvider));
            Services.AddSingleton(capOverride);
            Services.AddSingleton<ILlmSpendLedger>(spendLedger);
            Services.AddSingleton<IContentMaintenanceOrchestrator>(maint);
            Services.AddSingleton(autoApproveSettingsStore);
            Services.AddSingleton<ICreatorSourceStore>(creatorStore);
            Services.AddSingleton<ISkippedVideoStore>(skipped ?? new FakeSkippedVideoStore());
            Services.AddSingleton<IBlockedVideoStore>(blocked);
            var localSuppressionStore = suppressionStore ?? new FakeCreatorSuppressionStore();
            Services.AddSingleton<ICreatorSuppressionStore>(localSuppressionStore);
            Services.AddSingleton<ICreatorIdentityResolver>(identityResolver ?? new FakeCreatorIdentityResolver());

            // Why: Harvest page collaborators (Phase 82 SRP split) — the page now [Inject]s these
            // instead of the raw services directly, so bUnit's DI container needs them registered too.
            Services.AddSingleton(new HarvestQueueCoordinator(lister, resolver));
            Services.AddHarvestSessionState();
            Services.AddSingleton(harvestRunner);
            Services.AddSingleton(new AutoApproveSettingsCoordinator(autoApproveSettingsStore, autoApproveSignal, index));
            Services.AddSingleton(new CreatorManagementCoordinator(creatorStore, localSuppressionStore, TimeProvider.System, identityResolver ?? new FakeCreatorIdentityResolver(),
                new DeckFlow.Studio.Services.CreatorStyle.CreatorSuppressionGate(identityResolver ?? new FakeCreatorIdentityResolver(), localSuppressionStore)));
            Services.AddSingleton(new SpendCapCoordinator(spendLedger, capOverride));

            var cut = Render<Harvest>();
            WaitForPageReady(cut);
            return (cut, maint, harvestOrchestrator, lister);
        }

        private VideoStatusResolver BuildResolver(MapBlockedStore blocked, MapSiteIndexStore index)
        {
            return new VideoStatusResolver(blocked, index, new EmptySourceStore(), new EmptyVideoStore());
        }

        private static YouTubeChannelVideo Vid(string id, string title = "T", string? channelTitle = null, string channelId = "UCchan")
        {
            return new YouTubeChannelVideo
            {
                VideoId = id,
                Url = $"https://youtu.be/{id}",
                Title = title,
                ChannelId = channelId,
                ChannelTitle = channelTitle ?? "Chan",
                PublishedUtc = DateTimeOffset.UtcNow,
            };
        }

        private static ContentSiteIndexRow MakeIndexRow(
            string id,
            string approvalStatus,
            DateTimeOffset? pushedToProdUtc,
            bool isVisible)
        {
            return new ContentSiteIndexRow
            {
                Id = 1,
                Source = "test-channel",
                Title = "t",
                VideoUrl = $"https://youtu.be/{id}",
                ArtifactPath = $"content-kb/test-channel/{id}.md",
                IndexedUtc = DateTimeOffset.UtcNow,
                ArchetypeTags = Array.Empty<string>(),
                BracketTags = Array.Empty<string>(),
                CardCategoryTags = Array.Empty<string>(),
                ApprovalStatus = approvalStatus,
                PushedToProdUtc = pushedToProdUtc,
                IsVisible = isVisible,
                YoutubeVideoId = id,
            };
        }

        private static async Task BrowseChannelAsync(IRenderedComponent<Harvest> cut)
        {
            WaitForPageReady(cut);
            await cut.InvokeAsync(() => cut.Find("#channelInput").Change("https://youtube.com/@chan"));
            await cut.InvokeAsync(() => cut.FindAll("button").First(b => b.TextContent.Contains("Browse", StringComparison.Ordinal)).Click());
            cut.WaitForAssertion(() => Assert.DoesNotContain("Fetching channel videos", cut.Markup), UiTimeout);
        }

        private Task<IRenderedComponent<Harvest>> ReopenHarvestAfterExclusionsChangedAsync(
            IRenderedComponent<Harvest> cut, Action arrangeLoader) =>
            ReopenHarvestAsync(cut, () =>
            {
                Services.GetRequiredService<HarvestSessionState>().NotifyExclusionsChanged();
                arrangeLoader();
                return Task.CompletedTask;
            });

        private async Task<IRenderedComponent<Harvest>> ReopenHarvestAsync(
            IRenderedComponent<Harvest> cut, Func<Task>? afterDisposal = null)
        {
            cut.Dispose();
            if (afterDisposal is not null)
            {
                await afterDisposal();
            }

            return RenderReadyHarvest();
        }

        private IRenderedComponent<Harvest> RenderReadyHarvest()
        {
            var cut = Render<Harvest>();
            WaitForPageReady(cut);
            return cut;
        }

        private static void WaitForPageReady(IRenderedComponent<Harvest> cut)
        {
            cut.WaitForAssertion(
                () =>
                {
                    var marker = cut.Find("#harvestInitState");
                    Assert.Equal("true", marker.GetAttribute("data-ready"));
                },
                UiTimeout);
        }

        private sealed class MapBlockedStore : IBlockedVideoStore
        {
            public HashSet<string> Blocked { get; } = new();
            public Func<string, CancellationToken, Task<bool>>? BlockLookup { get; set; }

            public Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
            {
                return Task.CompletedTask;
            }

            public Task AddBlockAsync(string youtubeVideoId, string? reason, CancellationToken cancellationToken = default)
            {
                return Task.CompletedTask;
            }

            public Task<bool> RemoveBlockAsync(string youtubeVideoId, CancellationToken cancellationToken = default)
            {
                return Task.FromResult(true);
            }

            public Task<bool> IsBlockedAsync(string youtubeVideoId, CancellationToken cancellationToken = default)
            {
                return BlockLookup?.Invoke(youtubeVideoId, cancellationToken)
                    ?? Task.FromResult(Blocked.Contains(youtubeVideoId));
            }

            public Task<IReadOnlyList<BlockedVideo>> ListBlockedAsync(CancellationToken cancellationToken = default)
            {
                return Task.FromResult<IReadOnlyList<BlockedVideo>>(Blocked.Select(id => new BlockedVideo
                {
                    YoutubeVideoId = id,
                    BlockedUtc = DateTimeOffset.UtcNow,
                }).ToList());
            }
        }

        private sealed class MapSiteIndexStore : IContentSiteIndexStore
        {
            public Dictionary<string, ContentSiteIndexRow> Rows { get; } = new();

            /// <summary>Records every batch SetApprovalStatusAsync(keys, status) call (keys + status).</summary>
            public List<(IReadOnlyList<(string Type, string Value)> Keys, string Status)> ApprovalBatchCalls { get; } = new();

            public Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
            {
                return Task.CompletedTask;
            }

            public Task UpsertRowAsync(ContentSiteIndexRow row, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }


            public Task UpsertContentColumnsOnlyAsync(ContentSiteIndexRow row, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<ContentSiteIndexRow?> GetByNaturalKeyAsync(
                string naturalKeyType,
                string naturalKeyValue,
                CancellationToken cancellationToken = default)
            {
                return Task.FromResult(Rows.TryGetValue(naturalKeyValue, out var row) ? row : null);
            }


            public Task<IReadOnlyList<ContentSiteIndexRow>> GetApprovedRowsAsync(CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<IReadOnlyList<ContentSiteIndexRow>> GetAllRowsAsync(CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<ContentSiteIndexRow?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }




            public Task<int> DeleteByIdAsync(long id, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<int> DeleteAllRowsAsync(CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }




            public Task<int> SetApprovalStatusAsync(
                string naturalKeyType,
                string naturalKeyValue,
                string status,
                CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<int> SetApprovalStatusAsync(
                IReadOnlyList<(string Type, string Value)> keys,
                string status,
                CancellationToken cancellationToken = default)
            {
                ApprovalBatchCalls.Add((keys, status));
                return Task.FromResult(keys.Count);
            }

            public Task<int> MarkExportedAsync(
                IReadOnlyList<(string Type, string Value)> keys,
                DateTimeOffset pushedUtc,
                CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

        }

        private sealed class EmptySourceStore : IContentSourceStore
        {
            public Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
            {
                return Task.CompletedTask;
            }

            public Task<long> InsertSourceAsync(
                string sourceSlug,
                string displayName,
                string sourceType,
                string sourceUrl,
                CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<ContentSource?> GetSourceAsync(long id, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<ContentSource?> GetSourceByUrlAsync(string url, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task SetEnabledAsync(long id, bool isEnabled, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<IReadOnlyList<ContentSource>> ListEnabledSourcesAsync(CancellationToken cancellationToken = default)
            {
                return Task.FromResult((IReadOnlyList<ContentSource>)Array.Empty<ContentSource>());
            }
        }

        private sealed class EmptyVideoStore : IContentVideoStore
        {
            /// <inheritdoc />
            public Task<int> DeleteByCreatorAsync(CreatorIdentity identity, CancellationToken cancellationToken = default) => Task.FromResult(0);
            public Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
            {
                return Task.CompletedTask;
            }

            public Task<long> InsertVideoAsync(
                long sourceId,
                string? youtubeVideoId,
                string? rssGuid,
                string title,
                string videoUrl,
                DateTimeOffset? publishedUtc,
                string transcriptStatus,
                CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<IReadOnlyList<LegacyBracketTaggedItem>> ListLegacyBracketTaggedItemsAsync(CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<ContentVideo?> GetVideoByNaturalKeyAsync(
                string keyType,
                string key,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<ContentVideo?> GetVideoByYoutubeIdAsync(
                long sourceId,
                string youtubeVideoId,
                CancellationToken cancellationToken = default)
            {
                return Task.FromResult<ContentVideo?>(null);
            }

            public Task<IReadOnlyList<ContentVideo>> ListVideosPendingDistillAsync(long sourceId, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<IReadOnlyList<PendingDistillProjection>> ListPendingDistillDisplayAsync(long sourceId, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task UpdateTranscriptStatusAsync(long videoId, string status, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<long> InsertTranscriptAsync(long videoId, string source, string body, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<ContentTranscriptBody?> GetLatestTranscriptAsync(long videoId, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<long> InsertSummaryAsync(long videoId, string body, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<long> InsertClipAsync(
                long videoId,
                int timestampS,
                string excerpt,
                int sortOrder,
                CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<long> InsertTagAsync(
                long videoId,
                string dimension,
                string tagValue,
                CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task DeleteVideoAsync(long videoId, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<int> DeleteVideoByYoutubeIdAsync(string youtubeVideoId, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<int> DeleteAllVideosAsync(CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task ClearDistillOutputAsync(long videoId, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<string?> GetDistillStatusAsync(long videoId, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task SetDistillStatusAsync(long videoId, string status, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<int> CountTranscriptsByVideoAsync(long videoId, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<int> CountSummariesByVideoAsync(long videoId, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<int> CountClipsByVideoAsync(long videoId, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<int> CountTagsByVideoAsync(long videoId, CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }
        }

        private sealed class StubLister : IYouTubeChannelVideoLister
        {
            public IReadOnlyList<YouTubeChannelVideo> RecentResult { get; set; } = Array.Empty<YouTubeChannelVideo>();

            public IReadOnlyList<YouTubeChannelVideo> ByIdsResult { get; set; } = Array.Empty<YouTubeChannelVideo>();

            public Task<IReadOnlyList<YouTubeChannelVideo>> ListRecentAsync(string channelUrl, int limit, int skip = 0, CancellationToken ct = default)
            {
                return Task.FromResult(RecentResult);
            }

            public Task<IReadOnlyList<YouTubeChannelVideo>> GetByIdsAsync(IReadOnlyList<string> ids, CancellationToken ct = default)
            {
                return Task.FromResult(ByIdsResult);
            }

            public Task<IReadOnlyList<YouTubeChannelVideo>> ListPlaylistAsync(string playlistUrl, int limit, int skip = 0, CancellationToken ct = default)
            {
                return Task.FromResult((IReadOnlyList<YouTubeChannelVideo>)Array.Empty<YouTubeChannelVideo>());
            }
        }

        private sealed class RecordingHarvestOrchestrator : IHarvestOrchestrator
        {
            public List<IReadOnlyList<string>?> HarvestCalls { get; } = new();
            public TaskCompletionSource<bool>? StartedSignal { get; set; }
            public TaskCompletionSource<bool>? ReleaseSignal { get; set; }
            public HarvestResult? Result { get; set; }

            public async Task<HarvestResult> HarvestAsync(
                int limit,
                IReadOnlyList<string>? videoIds = null,
                long? sourceId = null,
                IOrchestratorProgress? progress = null,
                CancellationToken cancellationToken = default)
            {
                HarvestCalls.Add(videoIds);
                progress?.Report("harvest progress");
                StartedSignal?.TrySetResult(true);
                if (ReleaseSignal is not null)
                {
                    await ReleaseSignal.Task.WaitAsync(cancellationToken);
                }

                return Result ?? new HarvestResult
                {
                    Success = true,
                    Captions = videoIds?.Count ?? 0,
                };
            }
        }

        private sealed class StubSourceManager : IContentSourceManager
        {
            public Task<ContentSourceResult> EnsureYoutubeSourceAsync(
                string url,
                string name,
                IOrchestratorProgress? progress = null,
                CancellationToken cancellationToken = default)
            {
                return Task.FromResult(new ContentSourceResult
                {
                    Success = true,
                    Outcome = ContentSourceResult.ContentSourceOutcome.Added,
                    Id = 1L,
                });
            }

            public Task<ContentSourceResult> AddSourceAsync(
                string url,
                string name,
                string type,
                IOrchestratorProgress? progress = null,
                CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<ContentSourceResult> SetSourceEnabledAsync(
                long id,
                bool enabled,
                IOrchestratorProgress? progress = null,
                CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }
        }

        private sealed class StubLedger : ILlmSpendLedger
        {
            public Task RecordCallAsync(
                long videoId,
                int inputTokens,
                int outputTokens,
                decimal costUsd,
                string monthKey,
                CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public Task<decimal> GetMonthlyTotalAsync(string yearMonth, CancellationToken cancellationToken = default)
            {
                return Task.FromResult(0m);
            }

            public Task<bool> WouldExceedCapAsync(
                decimal projectedCallCostUsd,
                string monthKey,
                CancellationToken cancellationToken = default)
            {
                throw new NotSupportedException();
            }

            public decimal GetMonthlyCapUsd()
            {
                return 15m;
            }
        }

        // Recording/configurable distill fake (Codex MEDIUM): replaces the throwing stub so the
        // one-click harvest→distill chain can be exercised. Records the videoIds DistillAsync was
        // called with (proves harvest-ready-only input, HIGH #2) and returns a configured result.
        private sealed class RecordingDistillOrchestrator : IDistillOrchestrator
        {
            /// <summary>Pending-distill videos ListPendingDistillAsync returns (the harvest-ready set).</summary>
            public IReadOnlyList<PendingDistillVideo> Pending { get; set; } = Array.Empty<PendingDistillVideo>();

            public Func<CancellationToken, Task<IReadOnlyList<PendingDistillVideo>>>? PendingLoader { get; set; }

            /// <summary>The configured DistillResult DistillAsync returns for non-dry-run calls.</summary>
            public DistillResult? LiveResult { get; set; }

            public string? ProgressLine { get; set; }

            /// <summary>Every set of videoIds passed to a non-dry-run DistillAsync call, in order.</summary>
            public List<IReadOnlyList<string>?> DistillCalls { get; } = new();

            /// <summary>Whether any non-dry-run DistillAsync call was made.</summary>
            public bool LiveDistillCalled => DistillCalls.Count > 0;

            /// <summary>Whether the most recent live distill call requested re-distillation.</summary>
            public bool LastLiveRedistill { get; private set; }

            /// <inheritdoc />
            public Task<RedistillItemResult> RedistillItemAsync(
                string keyType,
                string key,
                bool isSubscriptionProvider,
                IOrchestratorProgress? progress = null,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<DistillResult> DistillAsync(
                int limit,
                bool dryRun,
                bool isSubscriptionProvider,
                bool redistill = false,
                IReadOnlyList<string>? videoIds = null,
                IOrchestratorProgress? progress = null,
                CancellationToken cancellationToken = default)
            {
                if (!dryRun)
                {
                    LastLiveRedistill = redistill;
                    DistillCalls.Add(videoIds);
                    // Mimic real behavior: a distilled video is no longer pending-distill, so a
                    // subsequent ListPendingDistillAsync drops it. Lets tests observe the post-op
                    // refresh of the pending list.
                    if (videoIds is not null)
                    {
                        Pending = Pending.Where(p => !videoIds.Contains(p.YoutubeVideoId)).ToList();
                    }
                }

                if (ProgressLine is not null)
                {
                    progress?.Report(ProgressLine);
                }

                var result = LiveResult ?? new DistillResult { Success = true };
                return Task.FromResult(result);
            }

            public Task<IReadOnlyList<PendingDistillVideo>> ListPendingDistillAsync(CancellationToken cancellationToken = default)
            {
                return PendingLoader?.Invoke(cancellationToken) ?? Task.FromResult(Pending);
            }
        }
    }
}
