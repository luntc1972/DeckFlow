using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using AngleSharp.Dom;
using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.Tests.Agent;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.Services.Agent;
using DeckFlow.Studio.Shared.Agent;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using static DeckFlow.Core.Tests.Agent.AgentRunReaderFixture;
using static DeckFlow.Studio.Tests.Services.Agent.AgentRunServiceTests;

namespace DeckFlow.Studio.Tests;

/// <summary>Exercises rejection drafts and refusals through the store-backed workbench page.</summary>
public sealed class AgentProposalDecisionTests : BunitContext
{
    private const string NextStep = "Tell the agent in its terminal to continue.";
    private const string Draft = "Keep the current revision.";
    private const string ReasonInput = ".stage-actions input[required][maxlength='2048']";
    private const string AcceptButton = ".stage-actions .decision-accept";
    private const string Banner = ".stale-proposal-banner";
    private const string ShowCurrent = Banner + " button";
    private const string Focus = "Blazor._internal.domWrapper.focus";
    private const string Reevaluated = "The agent evaluated this proposal again. Check the new result before you decide.";
    private const string RejectButton = ".stage-actions .decision-reject";
    private const BindingFlags PageMembers = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private readonly ManualAgentTimeProvider _clock = new();
    private readonly FakeAgentCliRunner _runner = new();

    /// <summary>Restores the first draft after a different proposal was opened.</summary>
    [Fact]
    public async Task Reason_SwitchToOtherProposalAndBack_IsKept()
    {
        using var run = CreateRun();
        var first = Store(run, Second);
        var second = Store(run, Third);
        using var page = Open(run);
        await SelectAsync(page, first.Id);
        await TypeReasonAsync(page);

        await SelectAsync(page, second.Id);
        Assert.Empty(page.Find(ReasonInput).GetAttribute("value") ?? string.Empty);
        await InputAsync(page, "Reason for the second proposal.");

        await SelectAsync(page, first.Id);

        Assert.Equal(Draft, page.Find(ReasonInput).GetAttribute("value"));
    }

    /// <summary>Keeps the draft when the run library is visited and the same run reopens.</summary>
    [Fact]
    public async Task Reason_RunLibraryVisitedAndSameRunReopened_IsKept()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = Open(run);
        await TypeReasonAsync(page);

        await OpenRunLibraryAsync(page);
        await LoadRunAsync(page, run.RunId);

        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        if (page.FindAll(ReasonInput).Count == 0)
        {
            await ClickAsync(page, RejectButton);
        }

        Assert.Equal(Draft, page.Find(ReasonInput).GetAttribute("value"));
    }

    /// <summary>Preserves the selected proposal and its draft when a sibling arrives.</summary>
    [Fact]
    public async Task Reason_NewProposalArrives_IsKept()
    {
        using var run = CreateRun();
        var first = Store(run, Second);
        using var page = Open(run);
        await TypeReasonAsync(page);

        var newcomer = Store(run, Third);
        await CheckFeedAsync(page);

        Assert.Single(page.FindAll($".proposal-entry[data-preview-id='{newcomer.Id}']"));
        Assert.Equal(first.Id, page.FindComponent<ProposalCard>().Instance.Proposal.PreviewId);
        Assert.Equal(Draft, page.Find(ReasonInput).GetAttribute("value"));
    }

    /// <summary>Shows the owner's draft as text when the open proposal loses its controls.</summary>
    [Fact]
    public async Task Reason_ProposalSupersededWhileTyping_StaysReadable()
    {
        using var run = CreateRun();
        var first = Store(run, Second);
        using var page = Open(run);
        await TypeReasonAsync(page);

        run.Apply(Store(run, Third));
        await CheckFeedAsync(page);

        var proposal = page.FindComponent<ProposalCard>().Instance.Proposal;
        Assert.Equal(first.Id, proposal.PreviewId);
        Assert.Equal(AgentStoredProposalStatus.Superseded, proposal.Status);
        Assert.Empty(page.FindAll(ReasonInput));
        Assert.Empty(page.FindAll(RejectButton));
        var state = page.Find(".proposal-decision-state");
        Assert.Equal($"Draft rejection reason: {Draft}", state.NextElementSibling!.TextContent.Trim());
        Assert.Null(state.NextElementSibling!.Closest("[aria-live], [role='status'], [role='alert']"));
    }

    /// <summary>Drops the draft and closes the reason field when another run opens.</summary>
    [Fact]
    public async Task Reason_OtherRunOpened_IsDropped()
    {
        using var run = CreateRun();
        using var other = CreateRun(run.Root);
        var first = Store(run, Second);
        var second = Store(other, Third);
        using var page = Open(run, other.RunGuid);
        await TypeReasonAsync(page);

        await LoadRunAsync(page, other.RunId);

        Assert.Equal(second.Id, page.FindComponent<ProposalCard>().Instance.Proposal.PreviewId);
        Assert.Empty(page.FindAll(ReasonInput));

        await LoadRunAsync(page, run.RunId);
        Assert.Equal(first.Id, page.FindComponent<ProposalCard>().Instance.Proposal.PreviewId);
        Assert.Empty(page.FindAll(ReasonInput));
        await ClickAsync(page, RejectButton);
        Assert.Empty(page.Find(ReasonInput).GetAttribute("value") ?? string.Empty);
    }

    /// <summary>Explains why a whitespace-only draft cannot be submitted.</summary>
    [Fact]
    public async Task Reject_BlankReason_StaysDisabledWithHint()
    {
        using var run = CreateRun();
        Store(run, Second);
        using var page = Open(run);
        await ClickAsync(page, RejectButton);

        await InputAsync(page, "   ");

        var button = page.Find(RejectButton);
        Assert.True(button.HasAttribute("disabled"));
        var hintId = button.GetAttribute("aria-describedby");
        Assert.NotNull(hintId);
        var hint = Assert.Single(page.FindAll($"#{hintId}"));
        Assert.Equal("Enter a rejection reason.", hint.TextContent.Trim());
        Assert.False(hint.HasAttribute("hidden"));
    }

    /// <summary>Shows the base and current revision when the store has moved.</summary>
    [Fact]
    public async Task Accept_StaleProposal_ShowsBannerWithBothRevisions()
    {
        using var run = CreateRun();
        Store(run, Second);
        using var page = OpenWithCli(run);

        var current = run.Apply(Store(run, Third)).CurrentRevisionId;
        await ClickDecisionAsync(page, run);

        AssertMovedBanner(page, run, current);
    }

    /// <summary>Refuses a click from a page rendered before the coordinator refreshed.</summary>
    [Fact]
    public async Task Accept_CoordinatorNewerThanRenderedPage_ShowsBannerAndGreyedCard()
    {
        using var run = CreateRun();
        Store(run, Second);
        using var page = OpenWithCli(run);
        var clicked = OpenCard(page);
        var current = run.Apply(Store(run, Third)).CurrentRevisionId;
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        QueueStatus(run);
        var refreshed = await coordinator.RefreshAfterFirstActionAsync(run.RunId, CancellationToken.None).WaitAsync(Timeout);
        Assert.Equal(current.ToString(), refreshed?.CurrentRevisionId);

        Assert.False(page.Find(AcceptButton).HasAttribute("disabled"));
        var before = _runner.Invocations.Count;
        await ClickDecisionAsync(page, run);

        AssertMovedBanner(page, run, current);
        AssertRefusedCard(page, clicked);
        Assert.Equal("status", Assert.Single(_runner.Invocations.Skip(before)).ExpectedCommand);
    }

    /// <summary>Shows the same refusal when the run moves after the CLI starts, for either verb.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Decision_StoreRefusesAfterGuardAllowed_ShowsSameBanner(bool reject)
    {
        using var run = CreateRun();
        var refused = Store(run, Second);
        var other = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);
        var clicked = OpenCard(page);
        if (reject)
        {
            await TypeReasonAsync(page);
        }

        var command = reject ? "reject" : "apply";
        var before = _runner.Invocations.Count;
        var current = await CompleteLateRefusalAsync(page, run, other, () => Task.CompletedTask, reject);
        AssertMovedBanner(page, run, current);
        AssertRefusedCard(page, clicked);
        if (reject)
        {
            AssertDraftInBanner(page);
        }

        Assert.Equal(new[] { command, "status" }, _runner.Invocations.Skip(before).Select(call => call.ExpectedCommand));
    }

    /// <summary>Keeps the draft readable during refusal and restores it when the proposal is pending again.</summary>
    [Fact]
    public async Task Reject_StaleProposal_KeepsTypedReason()
    {
        using var run = CreateRun();
        var preview = Store(run, Second);
        using var page = OpenWithCli(run);
        await TypeReasonAsync(page);

        run.Apply(Store(run, Third));
        await ClickDecisionAsync(page, run, RejectButton);
        AssertDraftInBanner(page);

        run.Rollback();
        await CheckFeedAsync(page);
        await ClickAsync(page, ShowCurrent);

        Assert.Empty(page.FindAll(Banner));
        Assert.Equal(preview.Id, OpenCard(page).PreviewId);
        Assert.Equal(Draft, page.Find(ReasonInput).GetAttribute("value"));
        Assert.False(page.Find(RejectButton).HasAttribute("disabled"));
    }

    /// <summary>Alerts on the first refusal render, greys the card, and removes decision controls and ordinary state text.</summary>
    [Fact]
    public async Task Refusal_CardIsGreyedAndHasNoControls()
    {
        using var run = CreateRun();
        var preview = Store(run, Second);
        using var page = OpenWithCli(run);
        var clicked = OpenCard(page);
        bool? firstMessageIsAlert = null;
        page.OnMarkupUpdated += (_, _) =>
        {
            if (page.FindAll(Banner + " > p:first-child").FirstOrDefault() is { } message)
            {
                firstMessageIsAlert ??= message.GetAttribute("role") == "alert";
            }
        };

        run.Evaluate(preview, 40, 70);
        await ClickDecisionAsync(page, run);

        AssertRefusedCard(page, clicked);
        Assert.True(firstMessageIsAlert is true);
        Assert.Empty(OperationStatus(page));
    }

    /// <summary>Retains the clicked card and its draft even when only a different proposal remains in storage.</summary>
    [Fact]
    public async Task Refusal_ProposalNoLongerStored_KeepsCardAndBanner()
    {
        using var run = CreateRun();
        var preview = Store(run, Second);
        using var page = OpenWithCli(run);
        var clicked = OpenCard(page);
        await TypeReasonAsync(page);
        var other = Store(run, Third);
        RemoveStoredProposal(run, preview.Id);

        await ClickDecisionAsync(page, run, RejectButton);
        AssertStillRefused();
        await CheckFeedAsync(page);
        AssertStillRefused();

        await ClickAsync(page, ShowCurrent);

        Assert.Empty(page.FindAll(Banner));
        Assert.Equal(other.Id, OpenCard(page).PreviewId);
        Assert.Empty(page.Find(ReasonInput).GetAttribute("value") ?? string.Empty);

        void AssertStillRefused()
        {
            AssertRefusedCard(page, clicked);
            Assert.Equal("This proposal is no longer stored in the run.", BannerMessage(page));
            AssertDraftInBanner(page);
            var entry = Assert.Single(page.FindAll(".proposal-entry"));
            Assert.Equal(other.Id, entry.GetAttribute("data-preview-id"));
        }
    }

    /// <summary>Shows the new evidence under the same preview ID only after leaving the refusal.</summary>
    [Fact]
    public async Task Refusal_SameProposalEvaluatedAgain_KeepsTheOldEvidence()
    {
        using var run = CreateRun();
        var preview = Store(run, Second);
        using var page = OpenWithCli(run);
        var clicked = OpenCard(page);
        var oldEvidence = page.Find(".proposal-measured").TextContent;

        run.Evaluate(preview, 40, 70, observedAt: _clock.GetUtcNow());
        await ClickDecisionAsync(page, run);
        AssertOldEvidence();
        await CheckFeedAsync(page);
        AssertOldEvidence();

        await ClickAsync(page, ShowCurrent);

        Assert.Empty(page.FindAll(Banner));
        Assert.Equal(preview.Id, OpenCard(page).PreviewId);
        Assert.NotEqual(Assert.Single(clicked.Goals).After, Assert.Single(OpenCard(page).Goals).After);
        Assert.NotEqual(oldEvidence, page.Find(".proposal-measured").TextContent);
        Assert.False(page.Find(AcceptButton).HasAttribute("disabled"));

        void AssertOldEvidence()
        {
            AssertRefusedCard(page, clicked);
            Assert.Equal(Reevaluated, BannerMessage(page));
            Assert.Equal(oldEvidence, page.Find(".proposal-measured").TextContent);
        }
    }

    /// <summary>Opens the first pending proposal and focuses the list after clearing the refusal.</summary>
    [Fact]
    public async Task ShowCurrentProposals_OpensFirstPendingAndClearsBanner()
    {
        using var run = CreateRun();
        var other = Store(run, Second);
        var refused = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);

        run.Evaluate(refused, 40, 70);
        await ClickDecisionAsync(page, run);
        Assert.Equal(Reevaluated, BannerMessage(page));

        await SelectAsync(page, other.Id);
        Assert.Empty(page.FindAll(Banner));
        var roundEntry = Assert.Single(page.FindAll($".proposal-entry[data-preview-id='{refused.Id}']"));
        Assert.NotEqual("Open refused proposal", roundEntry.TextContent.Trim());
        await SelectAsync(page, refused.Id);

        var firstPending = page.Find(".proposal-entry").GetAttribute("data-preview-id");
        var priorFocusCalls = JSInterop.Invocations[Focus].Count;

        await ClickAsync(page, ShowCurrent);

        Assert.Empty(page.FindAll(Banner));
        Assert.Equal(firstPending, OpenCard(page).PreviewId);
        Assert.Equal("true", page.Find(".proposal-entry").GetAttribute("aria-pressed"));
        AssertProposalListFocused(page, priorFocusCalls);
        Assert.Null(Services.GetRequiredService<AgentWorkbenchCoordinator>().GetSnapshot(run.RunId)?.DecisionRefusal);
    }

    /// <summary>Alerts again when the owner reopens a run whose refusal was already shown.</summary>
    [Fact]
    public async Task Refusal_RunLibraryVisitedThenRunReopened_AlertsAgain()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        run.Evaluate(proposal, 40, 70);
        await ClickDecisionAsync(page, run);
        Assert.Single(page.FindAll(Banner));

        await OpenRunLibraryAsync(page);
        bool? firstMessageIsAlert = null;
        page.OnMarkupUpdated += (_, _) =>
        {
            if (page.FindAll(Banner + " > p:first-child").FirstOrDefault() is { } message)
            {
                firstMessageIsAlert ??= message.GetAttribute("role") == "alert";
            }
        };
        QueueStatus(run);
        await LoadRunAsync(page, run.RunId);

        Assert.Single(page.FindAll(Banner));
        Assert.True(firstMessageIsAlert is true);
    }

    /// <summary>Clears the refusal status in Chat when a feed refresh removes the refusal.</summary>
    [Fact]
    public async Task Refusal_ClearedWhileChatIsOpen_ClearsStatus()
    {
        using var run = CreateRun();
        var refused = Store(run, Second);
        var competing = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);
        var current = await CompleteLateRefusalAsync(page, run, competing,
            () => ClickAsync(page, ".stage-dock button:nth-child(2)"));
        Assert.Equal(MovedMessage(run, current), OperationStatus(page));

        Services.GetRequiredService<AgentWorkbenchCoordinator>().ClearDecisionRefusal(run.RunId);
        run.Evaluate(run.Preview(adds: [Card(Land)], removes: [Card(Third)]), 40, 60);
        await CheckFeedAsync(page);

        Assert.Empty(OperationStatus(page));
    }

    /// <summary>Closes the only card and focuses the empty round text when it was decided elsewhere.</summary>
    [Fact]
    public async Task ShowCurrentProposals_NoPending_ShowsEmptyText()
    {
        using var run = CreateRun();
        var preview = Store(run, Second);
        using var page = OpenWithCli(run);

        run.Reject(preview.Id, "Decided elsewhere.");
        await ClickDecisionAsync(page, run);
        Assert.NotEmpty(BannerMessage(page));
        await ClickAsync(page, ShowCurrent);

        AssertFocused(page, "#workbench-stage p[tabindex='-1']");
        AssertClosed();
        await CheckFeedAsync(page);
        AssertClosed();

        void AssertClosed()
        {
            Assert.Equal("No undecided proposals in this round.", page.Find("#workbench-stage p[tabindex='-1']").TextContent.Trim());
            Assert.Empty(page.FindAll(Banner + ", .proposal-card, .proposal-entry"));
            Assert.NotEmpty(page.Find("[aria-label='Last decision']").TextContent);
        }
    }

    /// <summary>Keeps superseded siblings and focusable list when the stage closes without a pending proposal.</summary>
    [Fact]
    public async Task ShowCurrentProposals_OnlySupersededSiblings_KeepsListWithoutCard()
    {
        using var run = CreateRun();
        var preview = Store(run, Second);
        using var page = OpenWithCli(run);
        var sibling = Store(run, Third);

        run.Apply(preview);
        await ClickDecisionAsync(page, run);
        Assert.NotEmpty(BannerMessage(page));
        var priorFocusCalls = JSInterop.Invocations[Focus].Count;
        await ClickAsync(page, ShowCurrent);

        AssertProposalListFocused(page, priorFocusCalls);
        AssertClosed();
        await CheckFeedAsync(page);
        AssertClosed();

        void AssertClosed()
        {
            Assert.Empty(page.FindAll(Banner + ", .proposal-card"));
            var entry = Assert.Single(page.FindAll(".proposal-entry"));
            Assert.Equal(sibling.Id, entry.GetAttribute("data-preview-id"));
            Assert.Equal("false", entry.GetAttribute("aria-pressed"));
            Assert.Contains("Superseded", entry.TextContent);
        }
    }

    /// <summary>Does not alert again when the owner returns to a refusal already shown in Proposal review.</summary>
    [Fact]
    public async Task Refusal_ReturnsToProposalReviewAfterBannerWasShown_DoesNotAlertAgain()
    {
        using var run = CreateRun();
        var preview = Store(run, Second);
        using var page = OpenWithCli(run);
        run.Evaluate(preview, 40, 70);
        await ClickDecisionAsync(page, run);
        Assert.Single(page.FindAll(Banner));

        await ClickAsync(page, ".stage-dock button:nth-child(2)");
        Assert.Empty(page.FindAll(Banner));
        await ClickAsync(page, ".stage-dock button:first-child");

        Assert.Single(page.FindAll(Banner));
        Assert.Empty(page.FindAll(Banner + " [role='alert']"));
    }

    /// <summary>Shows a refusal only once and without an alert after returning to Proposal review.</summary>
    [Fact]
    public async Task Refusal_AlreadyAnnounced_RerenderDoesNotRepeatAlert()
    {
        using var run = CreateRun();
        var preview = Store(run, Second);
        using var page = OpenWithCli(run);
        run.Evaluate(preview, 40, 70);
        await ClickDecisionAsync(page, run);

        var message = BannerMessage(page);
        Assert.NotEmpty(message);
        var alert = Assert.Single(page.FindAll(Banner + " > p[role='alert']"));
        Assert.Equal(message, alert.TextContent.Trim());

        await ClickAsync(page, ".stage-dock button:nth-child(2)");
        await ClickAsync(page, ".stage-dock button:first-child");

        Assert.Single(page.FindAll("p, [role='status']"),
            element => element.TextContent.Trim() == message);
        Assert.Equal(message, BannerMessage(page));
        Assert.DoesNotContain(page.FindAll("[role='alert']"),
            element => element.TextContent.Contains(message, StringComparison.Ordinal));

        await ClickAsync(page, ".stage-dock button:first-child");

        Assert.Single(page.FindAll("p, [role='status']"),
            element => element.TextContent.Trim() == message);
        Assert.Equal(message, BannerMessage(page));
        Assert.DoesNotContain(page.FindAll("[role='alert']"),
            element => element.TextContent.Contains(message, StringComparison.Ordinal));
    }

    /// <summary>Announces a late refusal once and clears its status after the owner visits Proposal review.</summary>
    [Fact]
    public async Task Refusal_ArrivesAfterSameRunReopened_TellsOwnerOnce()
    {
        using var run = CreateRun();
        var refused = Store(run, Second);
        var competing = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);

        var current = await CompleteLateRefusalAsync(page, run, competing, async () =>
        {
            await ClickAsync(page, ".stage-dock button:nth-child(2)");
            await OpenRunLibraryAsync(page);
            QueueStatus(run);
            await LoadRunAsync(page, run.RunId);
        });

        Assert.Equal("true", page.Find(".stage-dock button:nth-child(2)").GetAttribute("aria-pressed"));
        Assert.Empty(page.FindAll(Banner));
        Assert.Equal(MovedMessage(run, current), OperationStatus(page));

        await ClickAsync(page, ".stage-dock button:first-child");

        Assert.Single(page.FindAll(Banner));
        AssertMovedBanner(page, run, current);
        Assert.Empty(OperationStatus(page));
        Assert.Empty(page.FindAll(Banner + " [role='alert']"));

        await ClickAsync(page, ".stage-dock button:nth-child(2)");

        Assert.Empty(OperationStatus(page));
    }

    /// <summary>Keeps the evidence the owner clicked when a late refusal follows reopening the same run.</summary>
    [Fact]
    public async Task Refusal_ArrivesAfterSameRunReopened_KeepsClickedProposal()
    {
        using var run = CreateRun();
        var refused = Store(run, Second);
        var competing = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);
        var clicked = OpenCard(page);

        await CompleteLateRefusalAsync(page, run, competing, async () =>
        {
            await OpenRunLibraryAsync(page);
            run.Evaluate(refused, 40, 70, observedAt: _clock.GetUtcNow());
            QueueStatus(run);
            await LoadRunAsync(page, run.RunId);
            await ClickAsync(page, ".stage-dock button:first-child");
        });

        AssertRefusedCard(page, clicked);
        Assert.Equal(BannerMessage(page), page.Find(Banner + " > p[role='alert']").TextContent.Trim());
        Assert.Empty(OperationStatus(page));
    }

    /// <summary>Shows stored proposal evidence when the owner reopens the run after a refusal.</summary>
    [Fact]
    public async Task Refusal_LandedThenRunReopenedFromLibrary_ShowsStoredProposal()
    {
        using var run = CreateRun();
        var refused = Store(run, Second);
        var competing = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);

        var current = await CompleteLateRefusalAsync(page, run, competing, async () =>
        {
            await OpenRunLibraryAsync(page);
            run.Evaluate(refused, 40, 70, observedAt: _clock.GetUtcNow());
            QueueStatus(run);
            await LoadRunAsync(page, run.RunId);
            await ClickAsync(page, ".stage-dock button:first-child");
        });

        const string after = ".proposal-card tbody td:nth-child(3)";
        Assert.Equal(MovedMessage(run, current), BannerMessage(page));
        Assert.Equal("60", Assert.Single(page.FindAll(after)).TextContent.Trim());

        await OpenRunLibraryAsync(page);
        QueueStatus(run);
        await LoadRunAsync(page, run.RunId);

        Assert.Equal(MovedMessage(run, current), BannerMessage(page));
        Assert.Equal("70", Assert.Single(page.FindAll(after)).TextContent.Trim());
    }

    /// <summary>Shows stored proposal evidence when the refusal arrives while the run library is open.</summary>
    [Fact]
    public async Task Refusal_LandsWhileLibraryIsOpen_ReopenedRunShowsStoredProposal()
    {
        using var run = CreateRun();
        var refused = Store(run, Second);
        var competing = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);

        await CompleteLateRefusalAsync(page, run, competing, async () =>
        {
            await OpenRunLibraryAsync(page);
            run.Evaluate(refused, 40, 70, observedAt: _clock.GetUtcNow());
        });

        Assert.NotNull(page.Find(".run-library"));

        QueueStatus(run);
        await LoadRunAsync(page, run.RunId);

        Assert.Equal("70", Assert.Single(page.FindAll(".proposal-card tbody td:nth-child(3)")).TextContent.Trim());
    }

    /// <summary>Announces a refusal in Chat when it arrives during a same-run reload.</summary>
    [Fact]
    public async Task Refusal_ArrivesWhileSameRunIsReloading_TellsOwnerOnce()
    {
        using var run = CreateRun();
        var refused = Store(run, Second);
        var competing = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);

        var current = await RefuseDuringSameRunReloadAsync(page, run, refused, competing, showChat: true);

        Assert.Equal("true", page.Find(".stage-dock button:nth-child(2)").GetAttribute("aria-pressed"));
        Assert.Empty(page.FindAll(Banner));
        Assert.Equal(MovedMessage(run, current), OperationStatus(page));

        await ClickAsync(page, ".stage-dock button:first-child");

        Assert.Single(page.FindAll(Banner));
        AssertMovedBanner(page, run, current);
        Assert.Empty(page.FindAll(Banner + " [role='alert']"));
        Assert.Empty(OperationStatus(page));

        await ClickAsync(page, ".stage-dock button:nth-child(2)");

        Assert.Empty(OperationStatus(page));
    }

    /// <summary>Keeps the clicked evidence when a refusal arrives during a same-run reload.</summary>
    [Fact]
    public async Task Refusal_ArrivesWhileSameRunIsReloading_KeepsClickedProposal()
    {
        using var run = CreateRun();
        var refused = Store(run, Second);
        var competing = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);
        var clicked = OpenCard(page);

        await RefuseDuringSameRunReloadAsync(page, run, refused, competing, showChat: false);
        await ClickAsync(page, ".stage-dock button:first-child");

        AssertRefusedCard(page, clicked);
        var alert = Assert.Single(page.FindAll(Banner + " [role='alert']"));
        Assert.Equal(BannerMessage(page), alert.TextContent.Trim());
        Assert.Empty(OperationStatus(page));
    }

    /// <summary>Announces a waiting refusal in Chat when the newer of two loads finishes.</summary>
    [Fact]
    public async Task Refusal_WaitingWhileLoadIsSuperseded_TellsOwnerOnce()
    {
        using var run = CreateRun();
        var refused = Store(run, Second);
        var competing = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);

        var current = await RefuseDuringSameRunReloadAsync(page, run, refused, competing,
            showChat: true, supersedeReload: true);

        var message = MovedMessage(run, current);
        Assert.Equal("true", page.Find(".stage-dock button:nth-child(2)").GetAttribute("aria-pressed"));
        Assert.Equal(message, OperationStatus(page));
        Assert.Single(page.FindAll("p, [role='status']"),
            element => element.TextContent.Trim() == message);
    }

    /// <summary>Preserves another operation's status when the banner announces a late refusal.</summary>
    [Fact]
    public async Task Refusal_ArrivesAfterSameRunReopened_KeepsOtherOperationStatus()
    {
        const string status = "Another operation completed.";
        using var run = CreateRun();
        var refused = Store(run, Second);
        var competing = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);

        var current = await CompleteLateRefusalAsync(page, run, competing, async () =>
        {
            await OpenRunLibraryAsync(page);
            QueueStatus(run);
            await LoadRunAsync(page, run.RunId);
            await page.InvokeAsync(() =>
            {
                Func<CancellationToken, Task<string>> operation = _ => Task.FromResult(status);
                var showResult = typeof(AgentWorkbench).GetMethod("ShowResultAsync", PageMembers);
                return Assert.IsAssignableFrom<Task>(showResult?.Invoke(page.Instance, [operation]));
            }).WaitAsync(Timeout);
            await ClickAsync(page, ".stage-dock button:first-child");
            Assert.Equal(status, OperationStatus(page));
        });

        AssertMovedBanner(page, run, current);
        Assert.Equal(status, OperationStatus(page));
    }

    /// <summary>Keeps a late refusal out of the other run the owner opened.</summary>
    [Fact]
    public async Task Refusal_ArrivesAfterOtherRunOpened_ShowsNothingInOtherRun()
    {
        using var run = CreateRun();
        using var other = CreateRun(run.Root);
        var refused = Store(run, Second);
        var competing = Store(run, Third);
        var otherProposal = Store(other, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);

        var current = await CompleteLateRefusalAsync(page, run, competing, async () =>
        {
            QueueStatus(other);
            await LoadRunAsync(page, other.RunId);
        });

        Assert.Equal(otherProposal.Id, OpenCard(page).PreviewId);
        Assert.Empty(page.FindAll(Banner + ", .proposal-card-inactive"));
        Assert.DoesNotContain(MovedMessage(run, current), OperationStatus(page));
    }

    /// <summary>Announces the refusal once and shows the stored evidence after the owner abandons another run's load.</summary>
    [Fact]
    public async Task Refusal_ArrivesWhileRunReloadsAfterOtherRunLoadAbandoned_TellsOwnerOnce()
    {
        using var run = CreateRun();
        using var other = CreateRun(run.Root);
        var refused = Store(run, Second);
        var competing = Store(run, Third);
        Store(other, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);
        var clicked = OpenCard(page);

        var current = await RefuseDuringSameRunReloadAsync(page, run, refused, competing,
            showChat: true, abandonedRun: other);

        var message = MovedMessage(run, current);
        Assert.Equal("true", page.Find(".stage-dock button:nth-child(2)").GetAttribute("aria-pressed"));
        Assert.Equal(message, OperationStatus(page));
        Assert.Single(page.FindAll("p, [role='status']"), element => element.TextContent.Trim() == message);

        await ClickAsync(page, ".stage-dock button:first-child");

        var stored = OpenCard(page);
        AssertRefusedCard(page, stored);
        Assert.NotSame(clicked, stored);
        Assert.Equal(refused.Id, stored.PreviewId);
        Assert.Equal("70", Assert.Single(stored.Goals).After);
    }

    /// <summary>Announces the refusal once on return from a fully opened run and shows the stored evidence.</summary>
    [Fact]
    public async Task Refusal_ArrivesWhileRunReloadsAfterOtherRunOpened_TellsOwnerOnce()
    {
        using var run = CreateRun();
        using var other = CreateRun(run.Root);
        var refused = Store(run, Second);
        var competing = Store(run, Third);
        Store(other, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);
        var clicked = OpenCard(page);

        var current = await RefuseDuringSameRunReloadAsync(page, run, refused, competing,
            showChat: true, openedRun: other);

        var message = MovedMessage(run, current);
        Assert.Equal("true", page.Find(".stage-dock button:last-child").GetAttribute("aria-pressed"));
        Assert.Equal(message, OperationStatus(page));
        Assert.Empty(page.FindAll(Banner));
        Assert.Single(page.FindAll("p, [role='status'], [role='alert']"),
            element => element.TextContent.Trim() == message);

        await ClickAsync(page, ".stage-dock button:first-child");
        if (page.FindComponents<ProposalCard>().SingleOrDefault()?.Instance.Proposal.PreviewId != refused.Id)
        {
            await SelectAsync(page, refused.Id);
        }

        var stored = OpenCard(page);
        AssertRefusedCard(page, stored);
        Assert.NotSame(clicked, stored);
        Assert.Equal(refused.Id, stored.PreviewId);
        Assert.Equal("70", Assert.Single(stored.Goals).After);
    }

    /// <summary>Shows the stored evidence when the owner visited another run during the pending decision.</summary>
    [Fact]
    public async Task Refusal_ArrivesAfterOtherRunVisited_ShowsReevaluatedProposal()
    {
        using var run = CreateRun();
        using var other = CreateRun(run.Root);
        var refused = Store(run, Second);
        var competing = Store(run, Third);
        Store(other, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);
        var clicked = OpenCard(page);

        var current = await CompleteLateRefusalAsync(page, run, competing, async () =>
        {
            QueueStatus(other);
            await LoadRunAsync(page, other.RunId);
            run.Evaluate(refused, 40, 70, observedAt: _clock.GetUtcNow());
            QueueStatus(run);
            await LoadRunAsync(page, run.RunId);
            await SelectAsync(page, refused.Id);
        });

        var stored = OpenCard(page);
        AssertMovedBanner(page, run, current);
        AssertRefusedCard(page, stored);
        Assert.NotSame(clicked, stored);
        Assert.Equal(refused.Id, stored.PreviewId);
        Assert.Equal("70", Assert.Single(stored.Goals).After);
    }

    /// <summary>Keeps the second run's clicked proposal when the first run finishes before the second.</summary>
    [Fact]
    public async Task Refusal_ArrivesWithDecisionsPendingInTwoRuns_KeepsSecondRunClick()
    {
        using var run = CreateRun();
        using var other = CreateRun(run.Root);
        var first = Store(run, Second);
        var firstCompeting = Store(run, Third);
        var second = Store(other, Second);
        var secondCompeting = Store(other, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, first.Id);

        AgentWorkbenchProposal? clicked = null;
        Task<Guid>? secondDecision = null;
        var secondReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSecond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await CompleteLateRefusalAsync(page, run, firstCompeting, async () =>
            {
                QueueStatus(other);
                await LoadRunAsync(page, other.RunId);
                await SelectAsync(page, second.Id);
                clicked = OpenCard(page);

                secondDecision = CompleteLateRefusalAsync(page, other, secondCompeting, async () =>
                {
                    await OpenRunLibraryAsync(page);
                    other.Evaluate(second, 40, 70, observedAt: _clock.GetUtcNow());
                    QueueStatus(other);
                    await LoadRunAsync(page, other.RunId);
                    secondReady.SetResult();
                    await releaseSecond.Task;
                });
                await secondReady.Task.WaitAsync(Timeout);
            });
        }
        finally
        {
            releaseSecond.SetResult();
        }

        var current = await Assert.IsAssignableFrom<Task<Guid>>(secondDecision).WaitAsync(Timeout);
        AssertMovedBanner(page, other, current);
        AssertRefusedCard(page, Assert.IsType<AgentWorkbenchProposal>(clicked));
    }

    /// <summary>Clears the pending click when a successful decision returns after reopening the run.</summary>
    [Fact]
    public async Task Accept_SucceedsAfterSameRunReopened_ClearsPendingClick()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        var clicked = OpenCard(page);
        var state = Assert.IsType<AgentDecisionViewState>(
            typeof(AgentWorkbench).GetField("_decisionView", PageMembers)?.GetValue(page.Instance));

        await StoreDecisionAsync(page, run, proposal, whilePending: async () =>
        {
            await OpenRunLibraryAsync(page);
            QueueStatus(run);
            await LoadRunAsync(page, run.RunId);
            Assert.True(state.IsPendingProposal(clicked));
        });

        Assert.False(state.IsPendingProposal(clicked));
    }

    /// <summary>Announces the refusal in operation status while the owner is in Chat.</summary>
    [Fact]
    public async Task Refusal_ArrivesWhileChatIsOpen_ShowsSentenceInStatus()
    {
        using var run = CreateRun();
        var refused = Store(run, Second);
        var other = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);
        var clicked = OpenCard(page);

        var current = await CompleteLateRefusalAsync(page, run, other,
            () => ClickAsync(page, ".stage-dock button:nth-child(2)"));

        Assert.Empty(page.FindAll(Banner));
        Assert.Equal(MovedMessage(run, current), OperationStatus(page));

        await ClickAsync(page, ".stage-dock button:first-child");

        AssertRefusedCard(page, clicked);
        Assert.Equal(MovedMessage(run, current), BannerMessage(page));
        Assert.Empty(OperationStatus(page));
        Assert.Empty(page.FindAll(Banner + " [role='alert']"));
    }

    /// <summary>Preserves the Chat refusal sentence when two Accept events share the same decision.</summary>
    [Fact]
    public async Task Accept_SecondEventBeforeButtonsDisable_TellsOwnerOnceInStatus()
    {
        await AssertDuplicateDecisionInChatAsync(reject: false);
    }

    /// <summary>Shows one alert on the refused proposal when two Accept events share the same decision.</summary>
    [Fact]
    public async Task Accept_SecondEventBeforeButtonsDisable_AlertsOnceInProposalReview()
    {
        using var run = CreateRun();
        var refused = Store(run, Second);
        var other = Store(run, Third);
        var runner = new DuplicateDecisionRunner(_runner);
        using var page = OpenWithCli(run, runner: runner);
        await SelectAsync(page, refused.Id);
        var clicked = OpenCard(page);
        var before = _runner.Invocations.Count;

        var current = await CompleteLateRefusalAsync(page, run, other, () => Task.CompletedTask,
            clickDecision: () => ClickDecisionTwiceAsync(page, runner, AcceptButton));

        Assert.Equal(new[] { "apply", "status" }, _runner.Invocations.Skip(before).Select(call => call.ExpectedCommand));
        Assert.Single(page.FindAll(Banner));
        Assert.Single(page.FindAll(Banner + " [role='alert']"));
        Assert.Equal(MovedMessage(run, current), BannerMessage(page));
        Assert.Empty(OperationStatus(page));
        AssertRefusedCard(page, clicked);
    }

    /// <summary>Preserves the Chat refusal sentence when two Reject events share the same decision.</summary>
    [Fact]
    public async Task Reject_SecondEventBeforeButtonsDisable_TellsOwnerOnceInStatus()
    {
        await AssertDuplicateDecisionInChatAsync(reject: true);
    }

    /// <summary>Announces the refusal without replacing the other proposal the owner has open.</summary>
    [Fact]
    public async Task Refusal_ArrivesWhileOtherProposalIsOpen_ShowsSentenceInStatus()
    {
        using var run = CreateRun();
        var refused = Store(run, Second);
        var other = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);

        var current = await CompleteLateRefusalAsync(page, run, other, () => SelectAsync(page, other.Id));

        Assert.Empty(page.FindAll(Banner));
        Assert.Equal(other.Id, OpenCard(page).PreviewId);
        Assert.Equal(MovedMessage(run, current), OperationStatus(page));
    }

    /// <summary>Reopens the original evidence after the owner visits two other proposals.</summary>
    [Fact]
    public async Task Refusal_OwnerOpensThirdProposalThenReturns_BannerAndCardAreStillThere()
    {
        using var run = CreateRun();
        var refused = Store(run, Second);
        var other = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);
        var clicked = OpenCard(page);
        await TypeReasonAsync(page);

        var current = await CompleteLateRefusalAsync(page, run, other, () => SelectAsync(page, other.Id), reject: true);
        var third = run.Evaluate(run.Preview(adds: [Card(Land)], removes: [Card(Third)]), 40, 60);
        await CheckFeedAsync(page);
        await SelectAsync(page, third.Id);

        Assert.Equal(third.Id, OpenCard(page).PreviewId);
        Assert.Empty(page.FindAll(Banner));
        var shortcut = Assert.Single(page.FindAll($".proposal-entry[data-preview-id='{refused.Id}']"));
        Assert.Equal("Open refused proposal", shortcut.TextContent.Trim());

        await SelectAsync(page, refused.Id);

        AssertRefusedCard(page, clicked);
        Assert.Equal(MovedMessage(run, current), BannerMessage(page));
        AssertDraftInBanner(page);
        Assert.Empty(OperationStatus(page));
        Assert.Empty(page.FindAll(Banner + " [role='alert']"));
    }

    /// <summary>Leaves the previous run's refusal behind and opens its latest card on return.</summary>
    [Fact]
    public async Task Refusal_OtherRunOpenedThenBack_ShowsNoBannerAndNormalCard()
    {
        using var run = CreateRun();
        using var other = CreateRun(run.Root);
        var refused = Store(run, Second);
        Store(other, Third);
        using var page = OpenWithCli(run);
        Assert.Equal("60", Assert.Single(OpenCard(page).Goals).After);

        run.Evaluate(refused, 40, 70, observedAt: _clock.GetUtcNow());
        await ClickDecisionAsync(page, run);
        Assert.Equal(Reevaluated, BannerMessage(page));

        QueueStatus(other);
        await LoadRunAsync(page, other.RunId);
        Assert.Null(Services.GetRequiredService<AgentWorkbenchCoordinator>().GetSnapshot(run.RunId)?.DecisionRefusal);

        QueueStatus(run);
        await LoadRunAsync(page, run.RunId);

        Assert.Empty(page.FindAll(Banner + ", .proposal-card-inactive"));
        Assert.Equal(refused.Id, OpenCard(page).PreviewId);
        Assert.Equal("70", Assert.Single(OpenCard(page).Goals).After);
        Assert.False(page.Find(AcceptButton).HasAttribute("disabled"));
    }

    /// <summary>Suppresses the old deck markers while keeping the refused card visible.</summary>
    [Fact]
    public async Task Refusal_KeptProposal_DoesNotMarkTheDeckPanel()
    {
        using var run = CreateRun();
        Store(run, Second);
        using var page = OpenWithCli(run);
        Assert.NotEmpty(page.FindAll(".proposal-marker-in"));
        Assert.NotEmpty(page.FindAll(".proposal-marker-out"));
        var clicked = OpenCard(page);
        var current = run.Apply(Store(run, Third)).CurrentRevisionId;

        await ClickDecisionAsync(page, run);

        AssertMovedBanner(page, run, current);
        AssertRefusedCard(page, clicked);
        Assert.Empty(page.FindAll(".proposal-marker-in, .proposal-marker-out"));
    }

    /// <summary>Drops the clicked evidence when the owner leaves the refusal.</summary>
    [Fact]
    public async Task ShowCurrentProposals_ClearingRefusal_DropsCapturedCard()
    {
        using var run = CreateRun();
        var preview = Store(run, Second);
        using var page = OpenWithCli(run);
        var clicked = OpenCard(page);
        run.Evaluate(preview, 40, 70);
        await ClickDecisionAsync(page, run);
        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var refusal = Assert.IsType<AgentDecisionRefusal>(coordinator.GetSnapshot(run.RunId)?.DecisionRefusal);
        var state = Assert.IsType<AgentDecisionViewState>(
            typeof(AgentWorkbench).GetField("_decisionView", PageMembers)!.GetValue(page.Instance));
        Assert.Same(clicked, state.GetRefusedProposal(refusal, null));

        await ClickAsync(page, ShowCurrent);

        Assert.Null(state.GetRefusedProposal(refusal, null));
    }

    /// <summary>Keeps the decision target selected while a feed refresh drops it from storage.</summary>
    [Fact]
    public async Task Decision_PendingRefreshDropsProposal_KeepsRefusalOnSelectedCard()
    {
        using var run = CreateRun();
        var preview = Store(run, Second);
        using var page = OpenWithCli(run);
        var clicked = OpenCard(page);
        var other = Store(run, Third);

        await CompleteLateRefusalAsync(page, run, other, async () =>
        {
            RemoveStoredProposal(run, preview.Id);
            await CheckFeedAsync(page);
            Assert.Equal(other.Id, OpenCard(page).PreviewId);
            Assert.Equal(preview.Id, Assert.IsType<string>(
                typeof(AgentWorkbench).GetField("_proposalId", PageMembers)!.GetValue(page.Instance)));
        });

        AssertRefusedCard(page, clicked);
    }

    /// <summary>Disables both controls and reports the local action while its result is pending.</summary>
    [Fact]
    public async Task Decision_Running_DisablesBothControlsAndSaysSo()
    {
        using var run = CreateRun();
        Store(run, Second);
        using var page = OpenWithCli(run);
        await TypeReasonAsync(page);
        var (reply, click, _) = await StartDecisionAsync(page);

        AssertDecisionBlocked(page);
        Assert.Contains("Studio is storing the decision.", page.Markup);

        QueueStatus(run);
        reply.SetResult(CliResult(AgentCliCompletion.AlreadyRunning));
        await click;
    }

    /// <summary>Preserves the evaluation links while a different proposal's decision runs.</summary>
    [Fact]
    public async Task Decision_Running_FailedGateStillShowsTheCounts()
    {
        using var run = CreateRun(hardGoal: true);
        var first = Store(run, Second);
        var blocked = run.Evaluate(run.Preview(adds: [Card(Third)], removes: [Card(First)]),
            60, 40, observedAt: _clock.GetUtcNow());
        using var page = OpenWithCli(run);
        await SelectAsync(page, first.Id);
        var (reply, click, _) = await StartDecisionAsync(page);
        await SelectAsync(page, blocked.Id);

        var counts = Assert.IsAssignableFrom<IElement>(page.Find(AcceptButton).PreviousElementSibling);
        Assert.Contains("1 failed gate", counts.TextContent);
        Assert.Single(counts.QuerySelectorAll("a"));
        AssertDecisionBlocked(page, checkAcceptReason: false);

        QueueStatus(run);
        reply.SetResult(CliResult(AgentCliCompletion.AlreadyRunning));
        await click;
    }

    /// <summary>Keeps the card and draft disabled for the same call after a feed update.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Decision_StillRunning_KeepsCardReasonAndDisabledControls(bool reject)
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        await TypeReasonAsync(page);
        var (reply, click, invocation) = await StartDecisionAsync(page, reject);
        using var reservation = Reserve(run, invocation.ExpectedCommand, invocation.OperationId);
        await ReturnStillRunningAsync(run, reply, click);

        AssertDecisionBlocked(page);
        Assert.Contains("Studio is storing the decision.", page.Markup);
        Store(run, Third);
        await CheckFeedAsync(page);
        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        Assert.Equal(Draft, page.Find(ReasonInput).GetAttribute("value"));
        AssertDecisionBlocked(page);

        QueueStatus(run);
        await EndCallAsync(page, reservation, 4);
    }

    /// <summary>Observes the shared registry at the next check without running a CLI command.</summary>
    [Fact]
    public async Task Decision_StartedInOtherCircuit_DisablesControlsAtNextCheck()
    {
        using var run = CreateRun();
        Store(run, Second);
        using var page = OpenWithCli(run);
        await TypeReasonAsync(page);
        var commands = _runner.Invocations.Count;
        using var reservation = Reserve(run, "apply", Guid.NewGuid());
        Assert.False(page.Find(AcceptButton).HasAttribute("disabled"));

        await CheckFeedAsync(page);
        AssertDecisionBlocked(page);
        Assert.Equal(Draft, page.Find(ReasonInput).GetAttribute("value"));
        Assert.Equal(commands, _runner.Invocations.Count);
        var renders = page.RenderCount;

        await CheckFeedAsync(page);
        Assert.Equal(renders, page.RenderCount);
        QueueStatus(run);
        await EndCallAsync(page, reservation, 4);
    }

    /// <summary>Shows a stored decision when the call finishes in the run library.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Decision_EndsStoredWhileRunLibraryShown_ShowsStoredStateOnReturn(bool reject)
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        await TypeReasonAsync(page);
        var (reply, click, invocation) = await StartDecisionAsync(page, reject);
        using var reservation = Reserve(run, invocation.ExpectedCommand, invocation.OperationId);
        await ReturnStillRunningAsync(run, reply, click);

        await OpenRunLibraryAsync(page);
        RecordDecision(run, proposal, reject);
        await EndCallAsync(page, reservation, 0);

        QueueStatus(run, used: 0);
        QueueStatus(run); // Refresh after the first-action check finds a proposal.
        await LoadRunAsync(page, run.RunId);

        var state = reject ? "Already rejected at 00:00" : "Already accepted at 00:00.";
        Assert.Contains(state, page.Find(".proposal-decision-state").TextContent);
        Assert.DoesNotContain("Studio is storing the decision.", page.Markup);
        Assert.DoesNotContain("The decision is still running.", page.Markup);
        Assert.DoesNotContain(NextStep, page.Markup);
    }

    /// <summary>Restores decision controls and the draft when the call finishes without storing a decision in the run library.</summary>
    [Fact]
    public async Task Decision_EndsUnstoredWhileRunLibraryShown_EnablesControlsOnReturn()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        await TypeReasonAsync(page);
        using var reservation = await AwaitDecisionAsync(page, run);

        await OpenRunLibraryAsync(page);
        await EndCallAsync(page, reservation, 4);

        QueueStatus(run, used: 0);
        QueueStatus(run); // Refresh after the first-action check finds a proposal.
        await LoadRunAsync(page, run.RunId);

        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        Assert.False(page.Find(AcceptButton).HasAttribute("disabled"));
        Assert.False(page.Find(RejectButton).HasAttribute("disabled"));
        Assert.DoesNotContain(AgentProposalDecisionGuard.OtherDecisionRunning, page.Markup);
        if (page.FindAll(ReasonInput).Count == 0)
        {
            await ClickAsync(page, RejectButton);
        }

        Assert.Equal(Draft, page.Find(ReasonInput).GetAttribute("value"));
    }

    /// <summary>Shows the stored rejection when the call finishes after reopening the run.</summary>
    [Fact]
    public async Task Decision_StillRunningThenRunLibraryVisited_ShowsStoredStateOnReturn()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        await TypeReasonAsync(page);
        var (reply, click, invocation) = await StartDecisionAsync(page, reject: true);
        using var reservation = Reserve(run, invocation.ExpectedCommand, invocation.OperationId);
        await ReturnStillRunningAsync(run, reply, click);

        await OpenRunLibraryAsync(page);
        QueueStatus(run, used: 0);
        QueueStatus(run); // Refresh after the first-action check finds a proposal.
        await LoadRunAsync(page, run.RunId);
        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);

        RecordDecision(run, proposal, reject: true);
        QueueStatus(run);
        await EndCallAsync(page, reservation, 0);

        Assert.Contains("Already rejected at 00:00", page.Find(".proposal-decision-state").TextContent);
        Assert.DoesNotContain("Studio is storing the decision.", page.Markup);
        Assert.DoesNotContain("The decision is still running.", page.Markup);
        Assert.DoesNotContain(NextStep, page.Markup);
    }

    /// <summary>Reports an unstored decision only after the pending proposal was read.</summary>
    [Fact]
    public async Task Decision_StillRunningThenCallEndsWithoutStoredDecision_EnablesControlsAndKeepsReason()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        await TypeReasonAsync(page);
        using var reservation = await AwaitDecisionAsync(page, run);

        QueueStatus(run);
        await EndCallAsync(page, reservation, 4);

        Assert.Equal("The decision was not stored.", OperationStatus(page));
        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        AssertDecisionEnabled(page);
    }

    /// <summary>Shows the proposal without claiming who decided it when no exit code was obtained.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Decision_StillRunningThenCallEndsWithoutExitCode_ShowsStoredStateWithoutAttribution(bool stored)
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        await TypeReasonAsync(page);
        using var reservation = await AwaitDecisionAsync(page, run);
        if (stored)
        {
            run.Apply(proposal);
        }

        QueueStatus(run);
        await EndCallAsync(page, reservation, null);

        Assert.Equal("Studio could not see how this decision ended.", OperationStatus(page));
        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        if (stored)
        {
            AssertRecordedDecision(page, "Already accepted at 00:00.");
        }
        else
        {
            AssertDecisionEnabled(page);
        }
    }

    /// <summary>Displays a rejection recorded by the store for either kind of failed apply.</summary>
    [Theory]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    public async Task Decision_StoreRecordsRejection_ShowsStoredRejectionAndKeepsReason(int exitCode, bool stillRunning)
    {
        using var run = CreateRun(hardGoal: true);
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        await TypeReasonAsync(page);
        var (reply, click, invocation) = await StartDecisionAsync(page);
        using var reservation = stillRunning ? Reserve(run, invocation.ExpectedCommand, invocation.OperationId) : null;
        if (stillRunning)
        {
            await ReturnStillRunningAsync(run, reply, click);
        }

        var refusal = RecordStoreRejection(run, proposal, exitCode);
        QueueStatus(run);
        if (reservation is not null)
        {
            await EndCallAsync(page, reservation, exitCode);
        }
        else
        {
            reply.SetResult(CliResult(AgentCliCompletion.Exited, exitCode, JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                command = "apply",
                ok = false,
                runId = run.RunGuid,
                error = new { code = refusal.Error.ToString() }
            })));
            await click;
        }

        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        AssertRecordedDecision(page, "The run store refused this proposal");
        Assert.Contains(refusal.Reason, page.Find(".proposal-decision-state").TextContent);
    }

    /// <summary>Retains the loaded view during a failed read and recovers on a later completion.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Decision_StillRunningThenCallEndsAndRunIsUnreadable_KeepsCardAndRecovers(bool previousStatusFailed)
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        await TypeReasonAsync(page);
        var (reply, click, invocation) = await StartDecisionAsync(page);
        using var reservation = Reserve(run, invocation.ExpectedCommand, invocation.OperationId);
        if (previousStatusFailed)
        {
            _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 1));
            reply.SetResult(CliResult(AgentCliCompletion.StillRunning));
            await click;
        }
        else
        {
            await ReturnStillRunningAsync(run, reply, click);
        }

        run.Apply(proposal);
        var statePath = Path.Combine(run.RunDirectory, AgentRunStore.StateFileName);
        var savedState = File.ReadAllBytes(statePath);
        File.WriteAllText(statePath, "{");
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 1));
        await EndCallAsync(page, reservation, 4);

        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        Assert.Equal(Draft, page.Find(ReasonInput).GetAttribute("value"));
        Assert.Single(page.FindComponents<AgentCliFailureNotice>());
        Assert.Empty(OperationStatus(page));
        Assert.DoesNotContain("Studio is storing the decision.", page.Markup);

        File.WriteAllBytes(statePath, savedState);
        using var later = Reserve(run, "observe", Guid.NewGuid());
        QueueStatus(run);
        await EndCallAsync(page, later, 0);
        AssertRecordedDecision(page, "Already accepted at 00:00.");
    }

    /// <summary>Does not infer a failed decision from a successful status call with unreadable proposals.</summary>
    [Fact]
    public async Task Decision_CallEndsAndProposalsAreUnreadable_DoesNotSayNotStored()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        await TypeReasonAsync(page);
        using var reservation = await AwaitDecisionAsync(page, run);
        var refusal = RecordStoreRejection(run, proposal, 5);
        var statePath = Path.Combine(run.RunDirectory, AgentRunStore.StateFileName);
        var savedState = File.ReadAllBytes(statePath);
        QueueStatus(run);
        File.WriteAllText(statePath, "{");

        await EndCallAsync(page, reservation, 4);

        Assert.Empty(OperationStatus(page));
        Assert.Null(Services.GetRequiredService<AgentWorkbenchCoordinator>().GetLoadFailure(run.RunId));
        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        File.WriteAllBytes(statePath, savedState);
        await CheckFeedAsync(page);
        AssertRecordedDecision(page, "The run store refused this proposal");
        Assert.Contains(refusal.Reason, page.Find(".proposal-decision-state").TextContent);
    }

    /// <summary>Uses an end received while the decision result is still in flight.</summary>
    [Fact]
    public async Task Decision_CallEndsUnstoredBeforeTheResultArrives_EnablesControls()
    {
        using var run = CreateRun();
        Store(run, Second);
        using var page = OpenWithCli(run);
        await TypeReasonAsync(page);
        var (reply, click, invocation) = await StartDecisionAsync(page);
        using var reservation = Reserve(run, invocation.ExpectedCommand, invocation.OperationId);

        QueueStatus(run);
        await EndCallAsync(page, reservation, 4);
        QueueStatus(run);
        await ReturnStillRunningAsync(run, reply, click);

        Assert.Equal("The decision was not stored.", OperationStatus(page));
        AssertDecisionEnabled(page);
    }

    /// <summary>Shows the stored result when the CLI's reply fails after writing it.</summary>
    [Fact]
    public async Task Decision_StoredButReplyFails_ShowsStoredDecisionWithoutAttribution()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        await TypeReasonAsync(page);
        using var reservation = await AwaitDecisionAsync(page, run);
        run.Apply(proposal);

        QueueStatus(run);
        await EndCallAsync(page, reservation, 1);

        Assert.Empty(OperationStatus(page));
        AssertRecordedDecision(page, "Already accepted at 00:00.");
    }

    /// <summary>Does not attribute a stored decision to the page when its own operation fails.</summary>
    [Theory]
    [InlineData("sibling")]
    [InlineData("other verb")]
    [InlineData("same verb")]
    public async Task Decision_StillRunning_OtherDecisionStored_IsNotTheSuccessOfThisPage(string otherDecision)
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        var sibling = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, proposal.Id);
        await TypeReasonAsync(page);
        var (reply, click, invocation) = await StartDecisionAsync(page);
        using var other = Reserve(run, otherDecision == "other verb" ? "reject" : "apply", Guid.NewGuid());
        if (otherDecision == "other verb")
        {
            run.Reject(proposal.Id, "Another owner rejected it.");
        }
        else
        {
            run.Apply(otherDecision == "sibling" ? sibling : proposal);
        }

        QueueStatus(run);
        await EndCallAsync(page, other, 0);
        using var own = Reserve(run, invocation.ExpectedCommand, invocation.OperationId);
        await ReturnStillRunningAsync(run, reply, click);

        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        Assert.Contains("Studio is storing the decision.", page.Markup);
        Assert.Contains("The decision is still running.", OperationStatus(page));

        QueueStatus(run);
        await EndCallAsync(page, own, 4);

        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        Assert.Contains(Draft, page.Markup);
        Assert.DoesNotContain(NextStep, page.Markup);
    }

    /// <summary>Confirms the stored feed update while the original process still runs.</summary>
    [Fact]
    public async Task Decision_StoredBeforeCallEnds_FeedUpdateIsConfirmed()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        await TypeReasonAsync(page);
        using var reservation = await AwaitDecisionAsync(page, run);
        var before = typeof(AgentWorkbench).GetField("_feedCursor", PageMembers)!.GetValue(page.Instance);

        run.Apply(proposal);
        await CheckFeedAsync(page);

        var after = typeof(AgentWorkbench).GetField("_feedCursor", PageMembers)!.GetValue(page.Instance);
        Assert.NotNull(after);
        Assert.NotEqual(before, after);
        AssertFeedCaughtUp(page, run);
        AssertRecordedDecision(page, "Already accepted at 00:00.");
        Assert.Contains("Studio is storing the decision.", page.Markup);

        QueueStatus(run);
        await EndCallAsync(page, reservation, 0);
        Assert.DoesNotContain("Studio is storing the decision.", page.Markup);
        Assert.Empty(page.FindAll(".proposal-rejection-draft"));
    }

    /// <summary>Preserves the typed reason and the adapter's concurrent-decision message.</summary>
    [Fact]
    public async Task Decision_AlreadyRunning_ShowsMessageAndKeepsReason()
    {
        using var run = CreateRun();
        Store(run, Second);
        using var page = OpenWithCli(run);
        await TypeReasonAsync(page);
        _runner.Enqueue(CliResult(AgentCliCompletion.AlreadyRunning));

        await ClickDecisionAsync(page, run);

        Assert.Equal(AgentProposalDecisionGuard.OtherDecisionRunning, OperationStatus(page));
        AssertDecisionEnabled(page);
        Assert.DoesNotContain("Studio is storing the decision.", page.Markup);
    }

    /// <summary>Replaces the card after one Accept click.</summary>
    [Fact]
    public async Task Accept_Succeeded_ReplacesCardWithLastDecisionAndNextStep()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);

        await StoreDecisionAsync(page, run, proposal);

        AssertSuccess(page, "Accepted at 00:00:");
    }

    /// <summary>Shows the accepted revision in the header and deck.</summary>
    [Fact]
    public async Task Accept_Succeeded_RefreshesDeckAndHeader()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        var before = page.Find(".run-meta").TextContent;
        var oldDeck = page.Find("#workbench-deck").TextContent;

        await StoreDecisionAsync(page, run, proposal);

        var snapshot = Services.GetRequiredService<AgentWorkbenchCoordinator>().GetSnapshot(run.RunId);
        Assert.NotNull(snapshot);
        Assert.Equal(run.State.CurrentRevisionId.ToString(), snapshot.CurrentRevisionId);
        Assert.Contains(snapshot.Run.CurrentRevisionLabel, page.Find(".run-meta").TextContent);
        Assert.NotEqual(before, page.Find(".run-meta").TextContent);
        Assert.NotEqual(oldDeck, page.Find("#workbench-deck").TextContent);
    }

    /// <summary>Shows the stored rejection reason together with the next step.</summary>
    [Fact]
    public async Task Reject_Succeeded_ShowsReasonAndNextStep()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);

        await StoreDecisionAsync(page, run, proposal, reject: true);

        AssertSuccess(page, $"Rejected at 00:00: {Draft}");
        Assert.Empty(page.FindAll(".proposal-rejection-draft"));
        Assert.DoesNotContain(Draft, OperationStatus(page));
    }

    /// <summary>Leaves undecided siblings available in the list.</summary>
    [Fact]
    public async Task Reject_Succeeded_LeavesSiblingsInTheList()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        var sibling = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, proposal.Id);

        await StoreDecisionAsync(page, run, proposal, reject: true);

        Assert.Empty(page.FindComponents<ProposalCard>());
        Assert.Equal("false", Entry(page, sibling.Id).GetAttribute("aria-pressed"));
    }

    /// <summary>Keeps the card closed through later checks and marks a truly new proposal.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Decision_SucceededWithUndecidedSibling_LeavesNoCardOpenAfterNextCheck(bool reject)
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        var sibling = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, proposal.Id);
        await StoreDecisionAsync(page, run, proposal, reject);

        var snapshot = Services.GetRequiredService<AgentWorkbenchCoordinator>().GetSnapshot(run.RunId);
        Assert.NotNull(snapshot);
        Assert.Equal(reject ? AgentStoredProposalStatus.Pending : AgentStoredProposalStatus.Superseded,
            Assert.Single(snapshot.Proposals ?? [], item => item?.PreviewId == sibling.Id).Status);
        Assert.Empty(page.FindComponents<ProposalCard>());
        await CheckFeedAsync(page);
        Assert.Empty(page.FindComponents<ProposalCard>());

        var newcomer = run.Preview(adds: [Card(Third)], removes: [Card(reject ? Land : Second)]);
        await CheckFeedAsync(page);

        Assert.Empty(page.FindComponents<ProposalCard>());
        Assert.Equal("New", Entry(page, newcomer.Id).QuerySelector(".badge")?.TextContent);
        Assert.Contains("1 new proposal.", page.Markup);
    }

    /// <summary>Allows the owner to open another proposal and keep it open.</summary>
    [Fact]
    public async Task Decision_Succeeded_SiblingCanBeOpenedFromTheList()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        var sibling = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, proposal.Id);
        await StoreDecisionAsync(page, run, proposal, reject: true);

        await SelectAsync(page, sibling.Id);
        await CheckFeedAsync(page);

        Assert.Equal(sibling.Id, OpenCard(page).PreviewId);
        Assert.DoesNotContain(NextStep, page.Markup);
    }

    /// <summary>Scopes the closed state to the run that stored the decision.</summary>
    [Fact]
    public async Task Decision_Succeeded_OtherRunOpened_OpensItsFirstProposal()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var other = CreateRun(run.Root);
        var otherProposal = Store(other, Third);
        using var page = OpenWithCli(run);
        await StoreDecisionAsync(page, run, proposal);

        QueueStatus(other);
        await LoadRunAsync(page, other.RunId);

        Assert.Equal(otherProposal.Id, OpenCard(page).PreviewId);
        Assert.DoesNotContain(NextStep, page.Markup);
    }

    /// <summary>Waits for the page's call to end even if a feed update has the record first.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Decision_StillRunningThenStored_ShowsSuccessState(bool reject, bool feedFirst)
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        await TypeReasonAsync(page);
        var (reply, click, invocation) = await StartDecisionAsync(page, reject);
        using var reservation = Reserve(run, invocation.ExpectedCommand, invocation.OperationId);
        await ReturnStillRunningAsync(run, reply, click);
        RecordDecision(run, proposal, reject);
        if (feedFirst)
        {
            await CheckFeedAsync(page);
        }

        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        Assert.Contains(Draft, page.Markup);
        Assert.Contains("Studio is storing the decision.", page.Markup);
        Assert.DoesNotContain(NextStep, page.Markup);

        QueueStatus(run);
        await EndCallAsync(page, reservation, 0);

        AssertSuccess(page, reject ? $"Rejected at 00:00: {Draft}" : "Accepted at 00:00:");
        Assert.Empty(page.FindAll("#workbench-run-changed"));
    }

    /// <summary>Uses the success fallback until the new decision record is readable.</summary>
    [Fact]
    public async Task Decision_StoredButRunIsUnreadable_ShowsNoOlderDecision()
    {
        using var run = CreateRun();
        var older = Store(run, Third);
        run.Reject(older.Id, "Older decision");
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        using var reservation = await AwaitDecisionAsync(page, run);
        run.Apply(proposal);
        var statePath = Path.Combine(run.RunDirectory, AgentRunStore.StateFileName);
        var savedState = File.ReadAllBytes(statePath);
        QueueStatus(run);
        File.WriteAllText(statePath, "{");

        await EndCallAsync(page, reservation, 0);

        AssertSuccess(page, "The decision is stored.");
        Assert.DoesNotContain("Older decision", page.Find("#workbench-stage").TextContent);
        AgentWorkbenchPageTests.AssertLastDecisionFocused(page, JSInterop.Invocations[Focus].Last().Arguments[0]);

        File.WriteAllBytes(statePath, savedState);
        await CheckFeedAsync(page);

        AssertSuccess(page, "Accepted at 00:00:");
    }

    /// <summary>Handles a successful call that ends before the timeout result reaches the page.</summary>
    [Fact]
    public async Task Decision_CallEndsStoredBeforeTheResultArrives_ShowsSuccessState()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        var (reply, click, invocation) = await StartDecisionAsync(page);
        using var reservation = Reserve(run, invocation.ExpectedCommand, invocation.OperationId);
        run.Apply(proposal);
        QueueStatus(run);
        await EndCallAsync(page, reservation, 0);

        QueueStatus(run);
        await ReturnStillRunningAsync(run, reply, click);

        AssertSuccess(page, "Accepted at 00:00:");
    }

    /// <summary>Confirms a decision in the follow-up check when a prior check is still running.</summary>
    [Fact]
    public async Task Decision_SucceedsDuringRunningCheck_IsHandledOnNextUpdate()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        var focused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var page = OpenWithCli(run, focused);
        var cursorField = typeof(AgentWorkbench).GetField("_feedCursor", PageMembers)!;
        var before = cursorField.GetValue(page.Instance);
        var checkEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hold = JSInterop.SetupVoid("sessionStorage.setItem", call =>
        {
            if (Equals(call.Arguments[0], $"deckflow-studio-run-feed:{run.RunId}"))
            {
                checkEntered.TrySetResult();
                return true;
            }

            return false;
        });
        // Hold the initial cursor write so the check has read the feed before the decision is stored.
        var check = CheckFeedAsync(page);
        var feed = Services.GetRequiredService<IAgentRunFeed>();
        AgentRunFeedCursor checkedCursor;
        Task decision;
        try
        {
            await checkEntered.Task.WaitAsync(Timeout);
            var checkedPage = feed.Read(run.RunGuid, null);
            checkedCursor = new AgentRunFeedCursor { Epoch = checkedPage.Epoch, Sequence = checkedPage.LatestSequence };
            decision = StoreDecisionAsync(page, run, proposal);
            if (await Task.WhenAny(focused.Task, decision).WaitAsync(Timeout) == decision)
            {
                await decision;
            }

            Assert.True(focused.Task.IsCompletedSuccessfully);
            await page.InvokeAsync(() =>
            {
                AssertSuccess(page, "Accepted at 00:00:");
                Assert.Equal(before, cursorField.GetValue(page.Instance));
            }).WaitAsync(Timeout);
        }
        finally
        {
            hold.SetVoidResult();
        }

        await check;
        await decision.WaitAsync(Timeout);
        var followUp = feed.Read(run.RunGuid, checkedCursor);
        Assert.Contains(followUp.Events, entry => entry.Kind == AgentRunFeedEventKind.DecisionRecorded);
        Assert.NotEqual(before, cursorField.GetValue(page.Instance));
        AssertFeedCaughtUp(page, run);
        AssertSuccess(page, "Accepted at 00:00:");
        Assert.Empty(page.FindAll("#workbench-run-changed"));
        Assert.DoesNotContain("new proposal.", page.Markup);
    }

    /// <summary>Does not announce the owner's own decision as news.</summary>
    [Fact]
    public async Task Decision_Succeeded_FeedEventOfOwnDecisionShowsNoNotice()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        var cursorField = typeof(AgentWorkbench).GetField("_feedCursor", PageMembers)!;
        var before = cursorField.GetValue(page.Instance);

        await StoreDecisionAsync(page, run, proposal);
        await CheckFeedAsync(page);

        Assert.NotEqual(before, cursorField.GetValue(page.Instance));
        AssertFeedCaughtUp(page, run);
        Assert.DoesNotContain("new proposal.", page.Markup);
        Assert.Empty(page.FindAll("#workbench-run-changed"));
    }

    /// <summary>Focuses the success line instead of the dock.</summary>
    [Fact]
    public async Task Decision_Succeeded_MovesFocusToLastDecision()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);

        await StoreDecisionAsync(page, run, proposal);

        Assert.Equal("Last decision", page.Find("#workbench-stage .last-decision").GetAttribute("aria-label"));
        AgentWorkbenchPageTests.AssertLastDecisionFocused(page, JSInterop.Invocations[Focus].Last().Arguments[0]);
    }

    /// <summary>Moves focus after a still-running decision finishes with a readable stored outcome.</summary>
    [Fact]
    public async Task Decision_StillRunningThenStored_MovesFocusToLastDecision()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = OpenWithCli(run);
        using var reservation = await AwaitDecisionAsync(page, run);
        var priorFocusCalls = JSInterop.Invocations[Focus].Count;

        run.Apply(proposal);
        QueueStatus(run);
        await EndCallAsync(page, reservation, 0);

        AssertSuccess(page, "Accepted at 00:00:");
        var focus = Assert.Single(JSInterop.Invocations[Focus].Skip(priorFocusCalls));
        AgentWorkbenchPageTests.AssertLastDecisionFocused(page, focus.Arguments[0]);
    }

    /// <summary>Keeps a card already open when a decision comes from elsewhere.</summary>
    [Fact]
    public async Task DecisionElsewhere_OpenCard_StaysOpenWithState()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = Open(run);

        run.Apply(proposal);
        await CheckFeedAsync(page);

        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        Assert.Equal("Already accepted at 00:00.", page.Find(".proposal-decision-state").TextContent.Trim());
        Assert.DoesNotContain(NextStep, page.Markup);
    }

    private void AssertFeedCaughtUp(IRenderedComponent<AgentWorkbench> page, AgentRunReaderFixture run)
    {
        var latest = Services.GetRequiredService<IAgentRunFeed>().Read(run.RunGuid, null);
        var cursor = new AgentRunFeedCursor { Epoch = latest.Epoch, Sequence = latest.LatestSequence };
        Assert.Equal(cursor, typeof(AgentWorkbench).GetField("_feedCursor", PageMembers)!.GetValue(page.Instance));
        var key = $"deckflow-studio-run-feed:{run.RunId}";
        var write = JSInterop.Invocations["sessionStorage.setItem"].Last(call => Equals(call.Arguments[0], key));
        Assert.Equal(cursor.ToString(), write.Arguments[1]);
    }

    private static void AssertSuccess(IRenderedComponent<AgentWorkbench> page, string decision)
    {
        Assert.Empty(page.FindComponents<ProposalCard>());
        Assert.Contains(decision, page.Find("#workbench-stage .last-decision").TextContent);
        Assert.Contains(NextStep, page.Find("#workbench-stage").TextContent);
    }

    private async Task StoreDecisionAsync(IRenderedComponent<AgentWorkbench> page, AgentRunReaderFixture run,
        AgentRevisionPreview proposal, bool reject = false, Func<Task>? whilePending = null)
    {
        if (reject)
        {
            await TypeReasonAsync(page);
        }

        var (reply, click, invocation) = await StartDecisionAsync(page, reject);
        try
        {
            if (whilePending is not null)
            {
                await whilePending();
            }

            RecordDecision(run, proposal, reject);
            QueueStatus(run);
            reply.SetResult(CliResult(AgentCliCompletion.Exited, 0, JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                command = invocation.ExpectedCommand,
                ok = true,
                runId = run.RunGuid,
                previewId = proposal.Id
            })));
        }
        finally
        {
            reply.TrySetCanceled();
        }
        await click;
    }

    private static void RecordDecision(AgentRunReaderFixture run, AgentRevisionPreview proposal, bool reject)
    {
        if (reject)
        {
            run.Reject(proposal.Id, Draft);
        }
        else
        {
            run.Apply(proposal);
        }
    }

    private async Task<(TaskCompletionSource<AgentCliRunResult> Reply, Task Click, AgentCliInvocation Invocation)>
        StartDecisionAsync(IRenderedComponent<AgentWorkbench> page, bool reject = false)
    {
        var before = _runner.Invocations.Count;
        var reply = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(reply.Task);
        var click = ClickAsync(page, reject ? RejectButton : AcceptButton);
        AgentCliInvocation? invocation = null;
        await page.InvokeAsync(() =>
        {
            invocation = Assert.Single(_runner.Invocations.Skip(before));
            Assert.Equal(reject ? "reject" : "apply", invocation.ExpectedCommand);
        }).WaitAsync(Timeout);
        return (reply, click, Assert.IsType<AgentCliInvocation>(invocation));
    }

    private AgentCliInFlightReservation Reserve(AgentRunReaderFixture run, string command, Guid operationId) =>
        Assert.IsType<AgentCliInFlightReservation>(Services.GetRequiredService<AgentCliInFlightRegistry>()
            .TryBegin(new AgentCliInFlightCall(operationId, run.RunGuid, command, _clock.GetUtcNow()), out _));

    private async Task<AgentCliInFlightReservation> AwaitDecisionAsync(
        IRenderedComponent<AgentWorkbench> page, AgentRunReaderFixture run)
    {
        var (reply, click, invocation) = await StartDecisionAsync(page);
        var reservation = Reserve(run, invocation.ExpectedCommand, invocation.OperationId);
        await ReturnStillRunningAsync(run, reply, click);
        return reservation;
    }

    private Task ReturnStillRunningAsync(AgentRunReaderFixture run, TaskCompletionSource<AgentCliRunResult> reply, Task click)
    {
        QueueStatus(run);
        reply.SetResult(CliResult(AgentCliCompletion.StillRunning));
        return click;
    }

    private static Task EndCallAsync(IRenderedComponent<AgentWorkbench> page, AgentCliInFlightReservation reservation,
        int? exitCode) => page.InvokeAsync(async () =>
        {
            reservation.Call.ExitCode = exitCode;
            reservation.Dispose();
            await page.Instance.CompletionRefresh;
        }).WaitAsync(Timeout);

    private (AgentErrorCode Error, string Reason) RecordStoreRejection(
        AgentRunReaderFixture run, AgentRevisionPreview proposal, int exitCode)
    {
        if (exitCode == 5)
        {
            run.AdvancePastDeadline();
        }
        else
        {
            run.Evaluate(proposal, 60, 40, observedAt: _clock.GetUtcNow());
        }

        var refused = run.TryApply(proposal);
        var error = Assert.IsType<AgentErrorCode>(refused.Error);
        if (exitCode == 5)
        {
            Assert.Equal(AgentErrorCode.DeadlineExpired, error);
        }

        return (error, Assert.IsType<string>(refused.Diagnostic));
    }

    private static void AssertDecisionBlocked(IRenderedComponent<AgentWorkbench> page, bool checkAcceptReason = true)
    {
        Assert.True(page.Find(AcceptButton).HasAttribute("disabled"));
        Assert.True(page.Find(RejectButton).HasAttribute("disabled"));
        Assert.Contains(AgentProposalDecisionGuard.OtherDecisionRunning,
            page.Find("#" + page.Find(RejectButton).GetAttribute("aria-describedby")).TextContent);
        if (checkAcceptReason)
        {
            Assert.Contains(AgentProposalDecisionGuard.OtherDecisionRunning,
                page.Find("#" + page.Find(AcceptButton).GetAttribute("aria-describedby")).TextContent);
        }
    }

    private static void AssertDecisionEnabled(IRenderedComponent<AgentWorkbench> page)
    {
        Assert.False(page.Find(AcceptButton).HasAttribute("disabled"));
        Assert.False(page.Find(RejectButton).HasAttribute("disabled"));
        Assert.Equal(Draft, page.Find(ReasonInput).GetAttribute("value"));
    }

    private static AngleSharp.Dom.IElement Entry(IRenderedComponent<AgentWorkbench> page, string id) =>
        Assert.Single(page.FindAll(".proposal-entry"), entry => entry.GetAttribute("data-preview-id") == id);

    private static void AssertRecordedDecision(IRenderedComponent<AgentWorkbench> page, string state)
    {
        Assert.Contains(state, page.Find(".proposal-decision-state").TextContent);
        Assert.Empty(page.FindAll(AcceptButton + ", " + RejectButton));
        Assert.Contains(Draft, page.Find(".proposal-rejection-draft").TextContent);
        Assert.DoesNotContain("The decision was not stored.", page.Markup);
        Assert.DoesNotContain("Tell the agent in its terminal to continue.", page.Markup);
    }

    private async Task AssertDuplicateDecisionInChatAsync(bool reject)
    {
        using var run = CreateRun();
        var refused = Store(run, Second);
        var other = Store(run, Third);
        var runner = new DuplicateDecisionRunner(_runner);
        using var page = OpenWithCli(run, runner: runner);
        await SelectAsync(page, refused.Id);
        var clicked = OpenCard(page);
        if (reject)
        {
            await TypeReasonAsync(page);
        }

        var command = reject ? "reject" : "apply";
        var button = reject ? RejectButton : AcceptButton;
        var before = _runner.Invocations.Count;
        var current = await CompleteLateRefusalAsync(page, run, other,
            () => ClickAsync(page, ".stage-dock button:nth-child(2)"), reject,
            () => ClickDecisionTwiceAsync(page, runner, button));

        Assert.Equal(new[] { command, "status" }, _runner.Invocations.Skip(before).Select(call => call.ExpectedCommand));
        Assert.Empty(page.FindAll(Banner));
        Assert.Equal(MovedMessage(run, current), OperationStatus(page));

        await ClickAsync(page, ".stage-dock button:first-child");

        AssertRefusedCard(page, clicked);
        Assert.Single(page.FindAll(Banner));
        Assert.Equal(MovedMessage(run, current), BannerMessage(page));
        Assert.Empty(OperationStatus(page));
        Assert.Empty(page.FindAll(Banner + " [role='alert']"));
    }

    private static Task ClickDecisionTwiceAsync(IRenderedComponent<AgentWorkbench> page,
        DuplicateDecisionRunner runner, string selector) =>
        page.InvokeAsync(() =>
        {
            var button = page.Find(selector);
            Task? second = null;
            // The coordinator has registered the pending decision when the CLI starts, and the first click
            // has not returned control to the renderer to disable the button.
            runner.OnNextInvocation = () => second = button.ClickAsync(new MouseEventArgs());
            var first = button.ClickAsync(new MouseEventArgs());
            var secondClick = Assert.IsAssignableFrom<Task>(second);
            Assert.False(secondClick.IsCompletedSuccessfully);
            return Task.WhenAll(first, secondClick);
        }).WaitAsync(Timeout);

    private sealed class DuplicateDecisionRunner(FakeAgentCliRunner runner) : IAgentCliRunner
    {
        public Action? OnNextInvocation { get; set; }

        public Task<AgentCliRunResult> RunAsync(AgentCliInvocation invocation, CancellationToken cancellationToken = default)
        {
            var result = runner.RunAsync(invocation, cancellationToken);
            var onInvocation = OnNextInvocation;
            OnNextInvocation = null;
            onInvocation?.Invoke();
            return result;
        }
    }

    private async Task<Guid> CompleteLateRefusalAsync(IRenderedComponent<AgentWorkbench> page, AgentRunReaderFixture run,
        AgentRevisionPreview competing, Func<Task> whilePending, bool reject = false, Func<Task>? clickDecision = null)
    {
        var command = reject ? "reject" : "apply";
        var before = _runner.Invocations.Count;
        var reply = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(reply.Task);
        var click = clickDecision?.Invoke() ?? ClickAsync(page, reject ? RejectButton : AcceptButton);
        Guid current;
        try
        {
            await page.InvokeAsync(() => Assert.Equal(command, Assert.Single(_runner.Invocations.Skip(before)).ExpectedCommand))
                .WaitAsync(Timeout);
            await whilePending();
            current = run.Apply(competing).CurrentRevisionId;
            QueueStatus(run);
        }
        finally
        {
            reply.SetResult(CliResult(AgentCliCompletion.Exited, 4, JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                command,
                ok = false,
                runId = run.RunGuid,
                error = new { code = nameof(AgentErrorCode.StaleRevision) }
            })));
        }

        await click;
        return current;
    }

    private async Task<Guid> RefuseDuringSameRunReloadAsync(IRenderedComponent<AgentWorkbench> page,
        AgentRunReaderFixture run, AgentRevisionPreview refused, AgentRevisionPreview competing, bool showChat,
        bool supersedeReload = false, AgentRunReaderFixture? abandonedRun = null, AgentRunReaderFixture? openedRun = null)
    {
        // Complete the CLI reply on the renderer so its continuation reaches the held status read before reopening.
        var reply = new TaskCompletionSource<AgentCliRunResult>();
        var decisionStatus = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reloadStatus = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var before = _runner.Invocations.Count;
        _runner.Enqueue(reply.Task);
        var click = ClickAsync(page, AcceptButton);
        await page.InvokeAsync(() => Assert.Equal("apply", Assert.Single(_runner.Invocations.Skip(before)).ExpectedCommand))
            .WaitAsync(Timeout);

        if (showChat)
        {
            await ClickAsync(page, ".stage-dock button:nth-child(2)");
        }

        var abandonedLoad = Task.CompletedTask;
        TaskCompletionSource<AgentCliRunResult>? abandonedStatus = null;
        // Why: Completing the other run's load changes the view selected when the original run reopens.
        if (openedRun is not null)
        {
            QueueStatus(openedRun);
            await page.InvokeAsync(() => SetRunParameterAsync(page, openedRun.RunId)).WaitAsync(Timeout);
        }
        else if (abandonedRun is null)
        {
            await ClickAsync(page, ".run-library-link");
            await page.InvokeAsync(() => SetRunParameterAsync(page, null)).WaitAsync(Timeout);
            Assert.NotNull(page.Find(".run-library"));
        }
        else
        {
            abandonedStatus = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _runner.Enqueue(abandonedStatus.Task);
            await page.InvokeAsync(() =>
            {
                abandonedLoad = SetRunParameterAsync(page, abandonedRun.RunId);
                Assert.Equal("status", Assert.Single(_runner.Invocations.Skip(before + 1)).ExpectedCommand);
            }).WaitAsync(Timeout);
            Assert.False(abandonedLoad.IsCompleted);
        }

        run.Evaluate(refused, 40, 70, observedAt: _clock.GetUtcNow());
        var current = run.Apply(competing).CurrentRevisionId;
        var status = StatusResult(run);
        var beforeDecisionStatus = _runner.Invocations.Count;
        _runner.Enqueue(decisionStatus.Task);
        _runner.Enqueue(reloadStatus.Task);
        var newerStatus = supersedeReload
            ? new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously)
            : null;
        if (newerStatus is not null)
        {
            _runner.Enqueue(newerStatus.Task);
        }

        var refusal = CliResult(AgentCliCompletion.Exited, 4, JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            command = "apply",
            ok = false,
            runId = run.RunGuid,
            error = new { code = nameof(AgentErrorCode.StaleRevision) }
        }));

        Task reload = Task.CompletedTask;
        Task newerReload = Task.CompletedTask;
        try
        {
            // Why: The refusal belongs to the original run even when the other run finishes loading.
            if (openedRun is not null)
            {
                Assert.DoesNotContain("Loading workbench…", page.Markup);
                Assert.Empty(page.FindAll(Banner));
                Assert.DoesNotContain(MovedMessage(run, current), page.Markup);
            }

            if (abandonedRun is not null)
            {
                Assert.Contains("Loading workbench…", page.Markup);
                Assert.Empty(page.FindAll(Banner));
                var message = MovedMessage(run, current);
                Assert.DoesNotContain(page.FindAll("[role='status']"),
                    element => element.TextContent.Contains(message, StringComparison.Ordinal));
            }

            await page.InvokeAsync(() =>
            {
                reply.SetResult(refusal);
                Assert.Equal("status", Assert.Single(_runner.Invocations.Skip(beforeDecisionStatus)).ExpectedCommand);
                reload = SetRunParameterAsync(page, run.RunId);
                if (newerStatus is not null)
                {
                    // The first reload holds the run's read gate once the decision status read finishes.
                    newerReload = LoadRunAsync(page, run.RunId);
                }

                Assert.Equal(beforeDecisionStatus + 1, _runner.Invocations.Count);
            }).WaitAsync(Timeout);
            Assert.False(reload.IsCompleted);

            decisionStatus.SetResult(status);
            await click;

            Assert.False(reload.IsCompleted);
            Assert.Contains("Loading workbench…", page.Markup);
            if (newerStatus is not null)
            {
                reloadStatus.SetResult(status);
                await reload.WaitAsync(Timeout);
                Assert.False(newerReload.IsCompleted);
            }
        }
        finally
        {
            decisionStatus.TrySetResult(status);
            reloadStatus.TrySetResult(status);
            newerStatus?.SetResult(status);
            if (abandonedRun is not null)
            {
                abandonedStatus?.TrySetResult(StatusResult(abandonedRun));
            }
        }

        await Task.WhenAll(reload, newerReload, abandonedLoad).WaitAsync(Timeout);
        return current;
    }

    private static Task SetRunParameterAsync(IRenderedComponent<AgentWorkbench> page, string? runId) =>
        page.Instance.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(AgentWorkbench.RunId)] = runId
        }));

    private IRenderedComponent<AgentWorkbench> OpenWithCli(AgentRunReaderFixture run, TaskCompletionSource? focused = null,
        IAgentCliRunner? runner = null)
    {
        Services.AddStoreBackedAgentWorkbench(run.Root);
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddSingleton<IAgentCliRunner>(runner ?? _runner);
        Services.AddScoped<NavRailState>();
        JSInterop.SetupVoid(Focus, _ =>
        {
            focused?.TrySetResult();
            return true;
        }).SetVoidResult();
        QueueStatus(run, used: 0);
        // The first-action check refreshes a status that still reports zero usage.
        QueueStatus(run);
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/agent-workbench?run={run.RunId}");
        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);
        Assert.Equal(new[] { "status", "status" }, _runner.Invocations.Select(call => call.ExpectedCommand));
        return page;
    }

    private void QueueStatus(AgentRunReaderFixture run, int? used = null) => _runner.Enqueue(StatusResult(run, used));

    private static AgentCliRunResult StatusResult(AgentRunReaderFixture run, int? used = null)
    {
        var reply = JsonNode.Parse(StatusReply(run.RunGuid, run.State.CurrentRevisionId))!;
        reply["data"]!["decklistRevisionId"] = Guid.Empty.ToString();
        reply["data"]!["mode"] = AgentMode.Tune.ToString();
        reply["status"]!["state"] = AgentWorkbenchRunState.Active.ToString();
        reply["status"]!["deadline"] = run.State.RunSpec.Authorization.Budget.Deadline.ToString("O");
        var proposed = used ?? run.State.RevisionPreviews.Count;
        var budget = reply["status"]!["budget"]!;
        budget["limits"]!["proposals"] = 12;
        budget["used"]!["proposals"] = proposed;
        budget["remaining"]!["proposals"] = 12 - proposed;
        return CliResult(AgentCliCompletion.Exited, 0, reply.ToJsonString());
    }

    private Task ClickDecisionAsync(IRenderedComponent<AgentWorkbench> page, AgentRunReaderFixture run, string selector = AcceptButton)
    {
        QueueStatus(run);
        return ClickAsync(page, selector);
    }

    private static AgentWorkbenchProposal OpenCard(IRenderedComponent<AgentWorkbench> page) =>
        page.FindComponent<ProposalCard>().Instance.Proposal;

    private static string BannerMessage(IRenderedComponent<AgentWorkbench> page) =>
        page.Find(Banner + " > p:first-child").TextContent.Trim();

    private static string OperationStatus(IRenderedComponent<AgentWorkbench> page) =>
        page.Find(".stage-actions > div[role='status'][aria-live='polite']").TextContent.Trim();

    private static void AssertMovedBanner(IRenderedComponent<AgentWorkbench> page, AgentRunReaderFixture run, Guid current)
    {
        var expected = MovedMessage(run, current);
        Assert.Equal(expected, BannerMessage(page));
        Assert.DoesNotContain(page.FindAll("[aria-live]"), element => element.TextContent.Contains(expected, StringComparison.Ordinal));
    }

    private static string MovedMessage(AgentRunReaderFixture run, Guid current)
    {
        static string Label(Guid id) => $"Revision {id.ToString("N")[..8]}";
        return $"The run moved to {Label(current)}. This proposal was made against {Label(run.Initial.RevisionId)}.";
    }

    private static void AssertRefusedCard(IRenderedComponent<AgentWorkbench> page, AgentWorkbenchProposal clicked)
    {
        Assert.Same(clicked, OpenCard(page));
        Assert.Equal("true", page.Find(".proposal-card.proposal-card-inactive").GetAttribute("aria-disabled"));
        Assert.Empty(page.FindComponents<ProposalActions>());
        Assert.Empty(page.FindAll(".proposal-decision-state, " + ReasonInput));
        Assert.NotEmpty(BannerMessage(page));
    }

    private static void AssertDraftInBanner(IRenderedComponent<AgentWorkbench> page)
    {
        Assert.Contains(Draft, page.Find(Banner + " .proposal-rejection-draft").TextContent);
        Assert.DoesNotContain(Draft, BannerMessage(page));
        Assert.DoesNotContain(page.FindAll("[aria-live]"), element => element.TextContent.Contains(Draft, StringComparison.Ordinal));
    }

    private void AssertProposalListFocused(IRenderedComponent<AgentWorkbench> page, int priorFocusCalls)
    {
        var target = page.Find("#workbench-stage [role='group'][aria-label='Proposal list']");
        Assert.Equal("-1", target.GetAttribute("tabindex"));
        var invocation = Assert.Single(JSInterop.Invocations[Focus].Skip(priorFocusCalls));
        // bUnit can leave the reference attribute empty on the retained list.
        var expected = Assert.IsType<ElementReference>(
            typeof(AgentWorkbench).GetField("_proposalListTarget", PageMembers)!.GetValue(page.Instance));
        var actual = Assert.IsType<ElementReference>(invocation.Arguments[0]);
        Assert.False(string.IsNullOrEmpty(actual.Id));
        Assert.Equal(expected.Id, actual.Id);
    }

    private void AssertFocused(IRenderedComponent<AgentWorkbench> page, string selector)
    {
        var target = page.Find(selector);
        Assert.Equal("-1", target.GetAttribute("tabindex"));
        JSInterop.Invocations[Focus].Last().Arguments[0].ShouldBeElementReferenceTo(target);
    }

    private AgentRunReaderFixture CreateRun(string? root = null, bool hardGoal = false) =>
        new(Deck(100, Card(First)), AgentMode.Tune,
            goals: [new AgentGoal
            {
                Kind = AgentGoalKind.Castability, Unit = AgentGoalUnit.PercentagePoints, IsHard = hardGoal,
                Floor = hardGoal ? 50 : null
            }],
            startTime: _clock.GetUtcNow(), root: root, runId: Guid.NewGuid());

    private AgentRevisionPreview Store(AgentRunReaderFixture run, Guid added) =>
        run.Evaluate(run.Preview(adds: [Card(added)], removes: [Card(First)]), 40, 60, observedAt: _clock.GetUtcNow());

    private static void RemoveStoredProposal(AgentRunReaderFixture run, string previewId)
    {
        var state = run.State;
        var files = new Dictionary<string, string>(state.RevisionPreviews);
        Assert.True(files.Remove(previewId));
        var payload = JsonSerializer.SerializeToElement(state with { RevisionPreviews = files }, AgentRunStore.JsonOptions);
        var sha256 = AgentHash.Sha256(AgentRunStore.Canonicalize(payload));
        File.WriteAllBytes(Path.Combine(run.RunDirectory, AgentRunStore.StateFileName),
            JsonSerializer.SerializeToUtf8Bytes(new { sha256, payload }));
    }

    private IRenderedComponent<AgentWorkbench> Open(AgentRunReaderFixture run, Guid? otherRun = null)
    {
        var state = run.State;
        var agent = new FakeAgentServices(AgentMode.Tune)
        {
            RunId = run.RunGuid,
            AdditionalRunId = otherRun,
            CurrentRevisionId = state.CurrentRevisionId,
            Deadline = state.RunSpec.Authorization.Budget.Deadline
        };
        Services.AddStoreBackedAgentWorkbench(run.Root);
        Services.AddSingleton<IAgentRunService>(agent);
        Services.AddSingleton<IAgentProposalService>(agent);
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddScoped<NavRailState>();
        JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true).SetVoidResult();
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/agent-workbench?run={run.RunId}");
        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);
        return page;
    }

    private static async Task TypeReasonAsync(IRenderedComponent<AgentWorkbench> page)
    {
        await ClickAsync(page, RejectButton);
        await InputAsync(page, Draft);
    }

    private static Task SelectAsync(IRenderedComponent<AgentWorkbench> page, string id) =>
        ClickAsync(page, $".proposal-entry[data-preview-id='{id}']");

    private static Task ClickAsync(IRenderedComponent<AgentWorkbench> page, string selector) =>
        page.InvokeAsync(() => page.Find(selector).ClickAsync(new MouseEventArgs())).WaitAsync(Timeout);

    private static Task InputAsync(IRenderedComponent<AgentWorkbench> page, string value) =>
        page.InvokeAsync(() => page.Find(ReasonInput).Input(value)).WaitAsync(Timeout);

    private static async Task CheckFeedAsync(IRenderedComponent<AgentWorkbench> page)
    {
        var poller = (AgentRunFeedPoller)typeof(AgentWorkbench).GetField("_feedPoller", PageMembers)!.GetValue(page.Instance)!;
        await poller.CheckNowAsync().WaitAsync(Timeout);
        await page.InvokeAsync(() => { }).WaitAsync(Timeout);
    }

    private static async Task OpenRunLibraryAsync(IRenderedComponent<AgentWorkbench> page)
    {
        await ClickAsync(page, ".run-library-link");
        await LoadRunAsync(page, null);
        Assert.NotNull(page.Find(".run-library"));
    }

    private static async Task LoadRunAsync(IRenderedComponent<AgentWorkbench> page, string? runId)
    {
        await page.InvokeAsync(async () =>
        {
            typeof(AgentWorkbench).GetProperty(nameof(AgentWorkbench.RunId))!.SetValue(page.Instance, runId);
            var load = (Task)typeof(AgentWorkbench).GetMethod("LoadAsync", PageMembers)!.Invoke(page.Instance, [true])!;
            await load;
            typeof(AgentWorkbench).GetMethod("StateHasChanged", PageMembers)!.Invoke(page.Instance, null);
        }).WaitAsync(Timeout);
    }
}
