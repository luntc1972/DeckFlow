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

    /// <summary>Greys the card and removes both decision controls and ordinary state text.</summary>
    [Fact]
    public async Task Refusal_CardIsGreyedAndHasNoControls()
    {
        using var run = CreateRun();
        var preview = Store(run, Second);
        using var page = OpenWithCli(run);
        var clicked = OpenCard(page);

        run.Evaluate(preview, 40, 70);
        await ClickDecisionAsync(page, run);

        AssertRefusedCard(page, clicked);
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
        Store(run, Second);
        var refused = Store(run, Third);
        using var page = OpenWithCli(run);
        await SelectAsync(page, refused.Id);

        run.Evaluate(refused, 40, 70);
        await ClickDecisionAsync(page, run);
        Assert.Equal(Reevaluated, BannerMessage(page));
        var firstPending = page.Find(".proposal-entry").GetAttribute("data-preview-id");
        var priorFocusCalls = JSInterop.Invocations[Focus].Count;

        await ClickAsync(page, ShowCurrent);

        Assert.Empty(page.FindAll(Banner));
        Assert.Equal(firstPending, OpenCard(page).PreviewId);
        Assert.Equal("true", page.Find(".proposal-entry").GetAttribute("aria-pressed"));
        AssertProposalListFocused(page, priorFocusCalls);
        Assert.Null(Services.GetRequiredService<AgentWorkbenchCoordinator>().GetSnapshot(run.RunId)?.DecisionRefusal);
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

    private async Task<Guid> CompleteLateRefusalAsync(IRenderedComponent<AgentWorkbench> page, AgentRunReaderFixture run,
        AgentRevisionPreview competing, Func<Task> whilePending, bool reject = false)
    {
        var command = reject ? "reject" : "apply";
        var before = _runner.Invocations.Count;
        var reply = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _runner.Enqueue(reply.Task);
        var click = ClickAsync(page, reject ? RejectButton : AcceptButton);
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

    private IRenderedComponent<AgentWorkbench> OpenWithCli(AgentRunReaderFixture run)
    {
        Services.AddStoreBackedAgentWorkbench(run.Root);
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddSingleton<IAgentCliRunner>(_runner);
        Services.AddScoped<NavRailState>();
        JSInterop.SetupVoid(Focus, _ => true).SetVoidResult();
        QueueStatus(run, used: 0);
        // The first-action check refreshes a status that still reports zero usage.
        QueueStatus(run);
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/agent-workbench?run={run.RunId}");
        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);
        Assert.Equal(new[] { "status", "status" }, _runner.Invocations.Select(call => call.ExpectedCommand));
        return page;
    }

    private void QueueStatus(AgentRunReaderFixture run, int? used = null)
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
        _runner.Enqueue(CliResult(AgentCliCompletion.Exited, 0, reply.ToJsonString()));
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

    private AgentRunReaderFixture CreateRun(string? root = null) =>
        new(Deck(100, Card(First)), AgentMode.Tune,
            goals: [new AgentGoal { Kind = AgentGoalKind.Castability, Unit = AgentGoalUnit.PercentagePoints }],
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

    private static async Task LoadRunAsync(IRenderedComponent<AgentWorkbench> page, string runId)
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
