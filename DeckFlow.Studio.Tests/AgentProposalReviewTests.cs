using System.Reflection;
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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using static DeckFlow.Core.Tests.Agent.AgentRunReaderFixture;

namespace DeckFlow.Studio.Tests;

/// <summary>Exercises round proposal review against a stored run.</summary>
public sealed class AgentProposalReviewTests : BunitContext
{
    private const string OwnerReason = "Keep the current revision.";
    private const string StoreReason = "The sealed deadline has expired.";
    private const string UnknownReason = "Apply failed with DeadlineExpired.";
    private readonly ManualAgentTimeProvider _clock = new();

    /// <summary>Shows card names and goal totals in each alternative.</summary>
    [Fact]
    public void List_TwoProposals_ShowsOneSummaryLineEach()
    {
        using var run = CreateRun();
        var first = Store(run, Second);
        var second = Store(run, Third);
        using var page = Open(run);

        Assert.Equal(2, page.FindAll("ul[aria-label='Round proposals'] li").Count);
        Assert.Contains("In: Fixture Second. Out: Fixture First.", Entry(page, first.Id).TextContent);
        Assert.Contains("In: Fixture Third. Out: Fixture First.", Entry(page, second.Id).TextContent);
        foreach (var proposal in Snapshot(run).Proposals)
        {
            Assert.Contains($"Goals met: {proposal.GoalsMetBefore} before, {proposal.GoalsMetAfter} after, of {proposal.GoalsMeasured}.",
                Entry(page, proposal.PreviewId).TextContent);
        }
    }

    /// <summary>Opens only the selected card and keeps a single action panel.</summary>
    [Fact]
    public async Task List_Selected_OpensThatCardAndOnlyThatCardHasControls()
    {
        using var run = CreateRun();
        var first = Store(run, Second);
        var second = Store(run, Third);
        using var page = Open(run);

        await Entry(page, second.Id).ClickAsync(new MouseEventArgs());

        Assert.Equal(second.Id, OpenCard(page).PreviewId);
        var selectedEntry = Assert.Single(page.FindAll(".proposal-entry[aria-pressed='true']"));
        Assert.Equal(second.Id, selectedEntry.GetAttribute("data-preview-id"));
        Assert.Equal("false", Entry(page, first.Id).GetAttribute("aria-pressed"));
        Assert.Single(page.FindComponents<ProposalActions>());
        Assert.Single(page.FindAll(".decision-accept"));
        Assert.Single(page.FindAll(".decision-reject"));
    }

    /// <summary>Shows the accepted revision label in a superseded sibling's entry.</summary>
    [Fact]
    public void List_SiblingAfterAccept_NamesTheAcceptedRevision()
    {
        using var run = CreateRun();
        var accepted = Store(run, Second);
        var sibling = Store(run, Third);
        run.Apply(accepted);
        using var page = Open(run);

        var label = Snapshot(run).Run.CurrentRevisionLabel;
        Assert.False(string.IsNullOrWhiteSpace(label));
        Assert.Contains($"Superseded by {label}", Entry(page, sibling.Id).TextContent);
    }

    /// <summary>Names the accepted revision when opening a superseded sibling, including after finish.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SupersededProposal_OpenCard_NamesAcceptedRevisionAndHasNoControls(bool finished)
    {
        using var run = CreateRun();
        var accepted = Store(run, Second);
        var sibling = Store(run, Third);
        var acceptedRevision = run.Apply(accepted).CurrentRevisionId;
        if (finished)
        {
            Assert.Null(run.Store.Finish(run.RunId, acceptedRevision).Error);
        }

        Connect(run);
        using var page = OpenReview(run.RunId);
        var label = Snapshot(run).Run.CurrentRevisionLabel;
        Assert.False(string.IsNullOrWhiteSpace(label));

        await page.InvokeAsync(() => Entry(page, sibling.Id).ClickAsync(new MouseEventArgs()));

        Assert.Equal(sibling.Id, OpenCard(page).PreviewId);
        AssertDecisionState(page, $"Superseded by {label}. The run moved to that revision.");
    }

    /// <summary>Shows a stored acceptance in the open review.</summary>
    [Fact]
    public async Task AppliedElsewhere_OpenCard_ShowsStateInsteadOfControls()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        Connect(run);
        using var page = OpenReview(run.RunId);

        run.Apply(proposal);
        await CheckFeedAsync(page);

        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        AssertDecisionState(page, $"Already accepted at {StoredDecisionTime(run)}.");
    }

    /// <summary>Opens the current proposal when the old card was decided while Chat was shown.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProposalView_EnteredAfterPinnedProposalWasDecidedElsewhere_OpensTheNewProposal(bool superseded)
    {
        using var run = CreateRun();
        using var page = Open(run);
        await SelectStageAsync(page, "Chat");
        var first = Store(run, Second);
        await CheckFeedAsync(page).WaitAsync(TimeSpan.FromSeconds(10));

        AgentRevisionPreview next;
        if (superseded)
        {
            run.Apply(Store(run, Third));
            next = run.Evaluate(run.Preview(adds: [Card(Second)], removes: [Card(Third)]),
                40, 60, observedAt: _clock.GetUtcNow());
        }
        else
        {
            run.Reject(first.Id, OwnerReason);
            next = Store(run, Third);
        }

        await CheckFeedAsync(page).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains("Proposal (1)", ProposalDock(page).TextContent);
        Assert.Equal("New", ProposalDock(page).QuerySelector(".badge")?.TextContent);

        await SelectStageAsync(page, "Proposal (");

        Assert.Equal(next.Id, OpenCard(page).PreviewId);
        Assert.Single(page.FindAll(".decision-accept"));
        Assert.Single(page.FindAll(".decision-reject"));
        Assert.Null(Entry(page, next.Id).QuerySelector(".badge"));
    }

    /// <summary>Shows the empty round when Chat's proposal was decided.</summary>
    [Fact]
    public async Task ProposalView_EnteredWithEmptyRound_OpensNoCard()
    {
        using var run = CreateRun();
        using var page = Open(run);
        await SelectStageAsync(page, "Chat");
        var proposal = Store(run, Second);
        await CheckFeedAsync(page).WaitAsync(TimeSpan.FromSeconds(10));
        run.Reject(proposal.Id, OwnerReason);
        await CheckFeedAsync(page).WaitAsync(TimeSpan.FromSeconds(10));

        await SelectStageAsync(page, "Proposal (");

        Assert.Empty(page.FindComponents<ProposalCard>());
        Assert.Contains("No undecided proposals in this round.", page.Find("#workbench-stage").TextContent);
    }

    /// <summary>Keeps a proposal that the owner was reading when it was decided elsewhere.</summary>
    [Fact]
    public async Task ProposalView_ShownWhenOpenProposalIsDecidedElsewhere_KeepsItOpen()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = Open(run);

        run.Reject(proposal.Id, OwnerReason);
        await CheckFeedAsync(page).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        Assert.Empty(page.FindAll(".decision-accept, .decision-reject"));
    }

    private static Task SelectStageAsync(IRenderedComponent<AgentWorkbench> page, string label) =>
        page.InvokeAsync(() => Assert.Single(page.FindAll(".stage-dock button"),
            button => button.TextContent.TrimStart().StartsWith(label, StringComparison.Ordinal)).ClickAsync(new MouseEventArgs()))
            .WaitAsync(TimeSpan.FromSeconds(10));

    /// <summary>Displays a recorded decision in the page clock's local zone.</summary>
    [Fact]
    public async Task Decision_NonUtcLocalZone_ShowsLocalDecisionTime()
    {
        _clock.Zone = TimeZoneInfo.CreateCustomTimeZone("Review test UTC+05:30", TimeSpan.FromMinutes(330),
            "Review test zone", "Review test zone");
        using var run = CreateRun();
        var proposal = Store(run, Second);
        Connect(run);
        using var page = OpenReview(run.RunId);

        run.Apply(proposal);
        await CheckFeedAsync(page);

        var recordedAt = Assert.Single(run.State.Decisions).RecordedAt;
        var localTime = TimeZoneInfo.ConvertTime(recordedAt, _clock.Zone)
            .ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        AssertDecisionState(page, $"Already accepted at {localTime}.");
    }

    /// <summary>Shows the owner's recorded rejection in the open review.</summary>
    [Fact]
    public async Task RejectedElsewhere_OpenCard_ShowsReasonInsteadOfControls()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        Connect(run);
        using var page = OpenReview(run.RunId);

        run.Reject(proposal.Id, OwnerReason);
        await CheckFeedAsync(page);

        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        AssertDecisionState(page, $"Already rejected at {StoredDecisionTime(run)}: {OwnerReason}");
    }

    /// <summary>Attributes an externally recorded refusal to the store.</summary>
    [Fact]
    public async Task RefusedByStore_OpenCard_DoesNotNameTheOwner()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        Connect(run);
        using var page = OpenReview(run.RunId);

        Assert.Equal(AgentErrorCode.DeadlineExpired, RefuseApply(run, proposal));
        await CheckFeedAsync(page);

        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        AssertDecisionState(page, $"The run store refused this proposal at {StoredDecisionTime(run)}: {StoreReason}");
    }

    /// <summary>Replaces both controls after the store records a rejection during Apply.</summary>
    [Fact]
    public async Task Accept_StoreRecordsItsOwnRejection_ReplacesControlsWithItsReason()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        var agent = Connect(run);
        using var page = OpenReview(run.RunId);
        agent.ApplyOverride = (_, view, context, _) =>
        {
            var id = view.PreviewId;
            Assert.Equal(proposal.Id, id.Value);
            Assert.Equal(AgentErrorCode.DeadlineExpired, RefuseApply(run, proposal));
            return Task.FromResult(AgentWorkbenchResult.ExecutionFailure(context.OperationId, "Refused"));
        };

        Assert.False(page.Find(".decision-accept").HasAttribute("disabled"));
        Assert.Empty(page.FindAll(".proposal-decision-state"));
        await ClickDecisionAsync(page, ".decision-accept");

        Assert.Equal(AgentErrorCode.DeadlineExpired, Assert.Single(run.State.Decisions).RefusalCode);
        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        AssertDecisionState(page, $"The run store refused this proposal at {StoredDecisionTime(run)}: {StoreReason}");
    }

    /// <summary>Shows a rejection whose stored origin cannot be determined.</summary>
    [Fact]
    public async Task RejectedWithUnknownOrigin_OpenCard_NamesNobody()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        Connect(run);
        using var page = OpenReview(run.RunId);

        run.Reject(proposal.Id, UnknownReason);
        await CheckFeedAsync(page);

        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        AssertDecisionState(page,
            $"Already rejected at {StoredDecisionTime(run)}: {UnknownReason} The run file does not say who rejected it.");
    }

    /// <summary>Shows the result of a successful decision when its record cannot be read.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Decision_SucceededWithoutRecord_ShowsStoredFallback(bool apply)
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        var agent = Connect(run);
        using var page = OpenReview(run.RunId);

        Task<AgentWorkbenchResult> Decide(AgentPreviewId id, AgentWorkbenchOperationContext context)
        {
            Assert.Equal(proposal.Id, id.Value);
            if (apply)
            {
                run.Apply(proposal);
            }
            else
            {
                run.Reject(proposal.Id, OwnerReason);
            }

            File.WriteAllText(Path.Combine(run.RunDirectory, "state.json"), "{");
            agent.StatusMissing = true;
            return Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, "Decided"));
        }

        agent.ApplyOverride = (_, view, context, _) => Decide(view.PreviewId, context);
        agent.RejectOverride = (request, context, _) => Decide(request.View.PreviewId, context);

        if (apply)
        {
            await ClickDecisionAsync(page, ".decision-accept");
        }
        else
        {
            await ClickDecisionAsync(page, ".decision-reject");
            await page.InvokeAsync(() => page.Find("input[maxlength='2048']").Input(OwnerReason));
            await ClickDecisionAsync(page, ".decision-reject");
        }

        Assert.Empty(page.FindComponents<ProposalCard>());
        Assert.Equal("The decision is stored.", page.Find("#workbench-stage .last-decision").TextContent.Trim());
        Assert.Contains("Tell the agent in its terminal to continue.", page.Find("#workbench-stage").TextContent);
    }

    /// <summary>Explains why an undecided proposal became superseded on finishing its run.</summary>
    [Fact]
    public void SupersededByFinishedRun_OpenCard_SaysRunIsFinished()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        Assert.Null(run.Store.Finish(run.RunId, run.Initial.RevisionId).Error);
        Assert.DoesNotContain(run.State.Decisions, decision => decision.Operation == AgentOperation.Apply);
        Connect(run);
        using var page = OpenReview(run.RunId);

        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        AssertDecisionState(page, "Superseded. The run is finished.");
    }

    /// <summary>Explains why proposals on either Analyze base have no decision controls.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnalyzeRun_OpenCard_SaysItCannotBeDecidedHere(bool imported)
    {
        using var run = CreateRun(AgentMode.Analyze);
        var revision = imported ? run.ImportAnalyzeVersion(Deck(100, Card(Second))) : run.Initial;
        var proposal = run.Preview(adds: [Card(Third)], removes: [Card(imported ? Second : First)],
            baseRevisionId: revision.RevisionId);
        Connect(run);
        using var page = OpenReview(run.RunId);

        var open = OpenCard(page);
        Assert.Equal(proposal.Id, open.PreviewId);
        Assert.Equal(imported ? AgentStoredProposalStatus.Superseded : AgentStoredProposalStatus.Pending, open.Status);
        AssertDecisionState(page, "This is an Analyze run. Its alternatives cannot be accepted or rejected here.");
    }

    /// <summary>Displays every alternative even when the round exceeds the limit.</summary>
    [Fact]
    public void List_FourProposals_ShowsAllAndTheRule()
    {
        using var run = CreateRun();
        var first = Store(run, Second);
        var second = Store(run, Third);
        var third = run.Preview(adds: [Card(Second), Card(Third)], removes: [Card(First), Card(Land)]);
        var fourth = run.Preview(adds: [Card(Second)], removes: [Card(Land)]);
        using var page = Open(run);

        Assert.Equal(4, page.FindAll(".proposal-entry").Count);
        foreach (var id in new[] { first.Id, second.Id, third.Id, fourth.Id })
        {
            Assert.NotNull(Entry(page, id));
        }

        Assert.Equal("The agent stored 4 alternatives. The rule is three at most.",
            page.Find("#workbench-stage > p").TextContent.Trim());
    }

    /// <summary>Shows three alternatives without the over-limit notice.</summary>
    [Fact]
    public void List_ExactlyThreeProposals_OmitsRuleNotice()
    {
        using var run = CreateRun();
        Store(run, Second);
        Store(run, Third);
        run.Preview(adds: [Card(Second), Card(Third)], removes: [Card(First), Card(Land)]);
        using var page = Open(run);

        Assert.Equal(3, Snapshot(run).UndecidedCount);
        Assert.Equal(3, page.FindAll(".proposal-entry").Count);
        Assert.DoesNotContain("The rule is three at most.", page.Find("#workbench-stage").TextContent);
    }

    /// <summary>Shows only the generic status for a superseded entry without a revision label.</summary>
    [Fact]
    public void List_SupersededWithoutLabel_ShowsOnlySuperseded()
    {
        var proposal = new AgentWorkbenchProposal("preview", "base", "candidate", [], [],
            false, true, AgentDisplayStatus.Unknown, "")
        {
            Status = AgentStoredProposalStatus.Superseded
        };
        using var list = Render<ProposalList>(parameters => parameters.Add(component => component.Proposals, [proposal]));

        var entry = list.Find(".proposal-entry");
        Assert.Equal("Superseded", Assert.Single(entry.Children).TextContent.Trim());
        Assert.DoesNotContain("Superseded by", entry.TextContent);
    }

    /// <summary>Shows omitted cards and the count of goals with no before value.</summary>
    [Fact]
    public void List_ExtraCardsAndUnknownBefore_ShowsSummaryCounts()
    {
        AgentCardChange[] adds =
        [
            new("First card", 1, AgentZone.MainDeck),
            new("Second card", 1, AgentZone.MainDeck),
            new("Third card", 1, AgentZone.MainDeck),
            new("Fourth card", 1, AgentZone.MainDeck)
        ];
        var proposal = new AgentWorkbenchProposal("preview", "base", "candidate", adds, [],
            true, false, AgentDisplayStatus.Pass, "")
        {
            Status = AgentStoredProposalStatus.Pending,
            GoalsMeasured = 1,
            GoalsMetAfter = 1,
            GoalsNotKnownBefore = 1
        };
        using var list = Render<ProposalList>(parameters => parameters.Add(component => component.Proposals, [proposal]));

        var summary = list.Find(".proposal-entry").TextContent;
        Assert.Contains("In: First card, Second card +2 more. Out: none.", summary);
        Assert.Contains("1 not known before.", summary);
    }

    /// <summary>Hides decision controls on a pending connected Analyze proposal.</summary>
    [Fact]
    public void Analyze_PendingProposalConnected_HasNoAcceptAndNoReject()
    {
        using var run = CreateRun(AgentMode.Analyze);
        var proposal = run.Preview(adds: [Card(Second)], removes: [Card(First)]);
        using var page = Open(run);

        Assert.False(Snapshot(run).IsPreview);
        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        Assert.Equal(AgentStoredProposalStatus.Pending, OpenCard(page).Status);
        Assert.Empty(page.FindAll(".decision-accept, .decision-reject"));
    }

    /// <summary>Opens the current round on a fresh page even when a stored proposal predates it.</summary>
    [Fact]
    public void Reload_OlderRoundAndCurrentRound_OpensFirstOfTheRound()
    {
        using var run = CreateRun();
        var older = Store(run, Third);
        run.AdvanceClock();
        var accepted = Store(run, Second);
        run.Apply(accepted);
        run.AdvanceClock();
        var first = StoreNextRound(run);
        run.AdvanceClock();
        var second = run.Preview(adds: [Card(Third)], removes: [Card(Second)]);
        using var page = Open(run);

        var stored = Snapshot(run).Proposals;
        Assert.Equal(new[] { older.Id, accepted.Id, first.Id, second.Id }, stored.Select(proposal => proposal.PreviewId));
        Assert.Equal(AgentStoredProposalStatus.Superseded, stored[0].Status);
        Assert.Null(stored[0].DecisionOutcome);
        Assert.False(stored[0].IsInRound);
        Assert.Equal(first.Id, OpenCard(page).PreviewId);
        Assert.Equal(new[] { first.Id, second.Id },
            page.FindAll(".proposal-entry").Select(entry => entry.GetAttribute("data-preview-id")));
        Assert.Equal("true", Entry(page, first.Id).GetAttribute("aria-pressed"));
        Assert.Equal("false", Entry(page, second.Id).GetAttribute("aria-pressed"));
        Assert.DoesNotContain(older.Id, page.Markup);
    }

    /// <summary>Shows the round-specific empty text for a run with only decided proposals.</summary>
    [Fact]
    public async Task Reload_EmptyRound_OpensNoCard()
    {
        using var run = CreateRun();
        run.Reject(Store(run, Second).Id, OwnerReason);
        using var page = Open(run);
        Assert.Equal("Chat", page.Find("#workbench-stage-heading").TextContent);

        await ProposalDock(page).ClickAsync(new MouseEventArgs());

        Assert.Empty(page.FindComponents<ProposalCard>());
        Assert.Empty(page.FindAll(".proposal-entry"));
        Assert.Contains("No undecided proposals in this round.", page.Find("#workbench-stage").TextContent);
    }

    /// <summary>A feed update keeps the open proposal even when another round starts.</summary>
    [Fact]
    public async Task LiveUpdate_OpenProposalLeavesTheRound_StaysOpen()
    {
        using var run = CreateRun();
        var older = Store(run, Third);
        using var page = Open(run);
        await _clock.WaitForTimerAsync(TimeSpan.FromSeconds(3));
        var accepted = Store(run, Second);
        run.Apply(accepted);
        var current = StoreNextRound(run);
        await CheckFeedAsync(page);

        var open = OpenCard(page);
        Assert.Equal(older.Id, open.PreviewId);
        Assert.False(open.IsInRound);
        Assert.Equal("true", Entry(page, older.Id).GetAttribute("aria-pressed"));

        await Entry(page, current.Id).ClickAsync(new MouseEventArgs());

        Assert.Equal(current.Id, OpenCard(page).PreviewId);
        Assert.Equal(current.Id, Assert.Single(page.FindAll(".proposal-entry")).GetAttribute("data-preview-id"));
    }

    /// <summary>Keeps a decided card open without applying its highlights to the deck.</summary>
    [Fact]
    public async Task Deck_DecidedEntryOpen_HasNoHighlight()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = Open(run);
        await _clock.WaitForTimerAsync(TimeSpan.FromSeconds(3));
        Assert.NotEmpty(page.FindComponent<DeckPanel>().Instance.ProposalAdds);
        Assert.NotEmpty(page.FindComponent<DeckPanel>().Instance.ProposalRemoves);
        string[] controls = ["Request explanation", "Compare", "Request more observations"];
        foreach (var control in controls)
        {
            Assert.Contains(control, page.FindAll(".stage-actions button").Select(button => button.TextContent.Trim()));
        }

        run.Reject(proposal.Id, OwnerReason);
        await CheckFeedAsync(page);

        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        Assert.Equal(AgentStoredProposalStatus.Rejected, OpenCard(page).Status);
        Assert.Empty(page.FindComponent<DeckPanel>().Instance.ProposalAdds);
        Assert.Empty(page.FindComponent<DeckPanel>().Instance.ProposalRemoves);
        foreach (var control in controls)
        {
            Assert.DoesNotContain(control, page.FindAll(".stage-actions button").Select(button => button.TextContent.Trim()));
        }

        Assert.Empty(JSInterop.Invocations["Blazor._internal.domWrapper.focus"]);
    }

    /// <summary>Labels a decided proposal while its entry remains open.</summary>
    [Theory]
    [InlineData(AgentProposalDecisionOutcome.Accepted, "Accepted")]
    [InlineData(AgentProposalDecisionOutcome.RejectedByOwner, "Rejected")]
    [InlineData(AgentProposalDecisionOutcome.RefusedByStore, "Refused by the run store")]
    public async Task List_OpenDecidedProposal_ShowsDecisionLabel(AgentProposalDecisionOutcome outcome, string label)
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = Open(run);
        await _clock.WaitForTimerAsync(TimeSpan.FromSeconds(3));

        switch (outcome)
        {
            case AgentProposalDecisionOutcome.Accepted:
                run.Apply(proposal);
                break;
            case AgentProposalDecisionOutcome.RejectedByOwner:
                run.Reject(proposal.Id, OwnerReason);
                break;
            case AgentProposalDecisionOutcome.RefusedByStore:
                Assert.Equal(AgentErrorCode.DeadlineExpired, RefuseApply(run, proposal));
                break;
        }

        await CheckFeedAsync(page);

        var open = OpenCard(page);
        Assert.Equal(proposal.Id, open.PreviewId);
        Assert.Equal(outcome, open.DecisionOutcome);
        Assert.False(open.IsInRound);
        var entry = Entry(page, proposal.Id);
        Assert.Equal("true", entry.GetAttribute("aria-pressed"));
        Assert.Equal(label, Assert.Single(entry.Children).TextContent.Trim());
    }

    /// <summary>Uses the recorded decision source to render the correct wording.</summary>
    [Theory]
    [InlineData(AgentProposalDecisionOutcome.Accepted)]
    [InlineData(AgentProposalDecisionOutcome.RejectedByOwner)]
    [InlineData(AgentProposalDecisionOutcome.RefusedByStore)]
    [InlineData(AgentProposalDecisionOutcome.RejectedUnknownOrigin)]
    public void Dock_AfterDecision_ShowsLastDecisionLine(AgentProposalDecisionOutcome outcome)
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        switch (outcome)
        {
            case AgentProposalDecisionOutcome.Accepted:
                run.Apply(proposal);
                break;
            case AgentProposalDecisionOutcome.RejectedByOwner:
                run.Reject(proposal.Id, OwnerReason);
                break;
            case AgentProposalDecisionOutcome.RefusedByStore:
                Assert.Equal(AgentErrorCode.DeadlineExpired, RefuseApply(run, proposal));
                break;
            case AgentProposalDecisionOutcome.RejectedUnknownOrigin:
                run.Reject(proposal.Id, UnknownReason);
                break;
        }

        using var page = Open(run);
        var snapshot = Snapshot(run);
        Assert.Equal(outcome, snapshot.LastDecision!.Outcome);
        var time = AgentRunClockText.FormatLocalTime(snapshot.LastDecision.DecidedAt, _clock.GetUtcNow(), _clock.LocalTimeZone);
        var expected = outcome switch
        {
            AgentProposalDecisionOutcome.Accepted =>
                $"Accepted at {time}: In: Fixture Second. Out: Fixture First. {snapshot.Run.CurrentRevisionLabel}.",
            AgentProposalDecisionOutcome.RejectedByOwner => $"Rejected at {time}: {OwnerReason}",
            AgentProposalDecisionOutcome.RefusedByStore => $"Refused by the run store at {time}: {StoreReason}",
            _ => $"Rejected at {time}: {UnknownReason} The run file does not say who rejected it."
        };
        Assert.Equal(expected, Assert.Single(page.FindAll(".last-decision")).TextContent.Trim());
    }

    /// <summary>Excludes superseded siblings and decided proposals from the dock count.</summary>
    [Fact]
    public void Dock_Count_CountsPendingOnly()
    {
        using var run = CreateRun();
        var accepted = Store(run, Second);
        Store(run, Third);
        run.Apply(accepted);
        using var page = Open(run);

        Assert.Single(page.FindAll(".proposal-entry"));
        Assert.StartsWith("Proposal (0)", ProposalDock(page).TextContent.Trim());
    }

    /// <summary>Moves focus to the dock on store refusal and to the last decision on owner rejection.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Decision_ControlRemoved_FocusesDockOrLastDecision(bool storeRefusal)
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        var agent = Connect(run);
        agent.ApplyOverride = (_, view, context, _) =>
        {
            var id = view.PreviewId;
            Assert.Equal(proposal.Id, id.Value);
            Assert.Equal(AgentErrorCode.DeadlineExpired, RefuseApply(run, proposal));
            return Task.FromResult(AgentWorkbenchResult.ExecutionFailure(context.OperationId, "Refused"));
        };
        agent.RejectOverride = (request, context, _) =>
        {
            Assert.Equal(proposal.Id, request.View.PreviewId.Value);
            run.Reject(proposal.Id, request.Rationale);
            return Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, "Rejected"));
        };
        using var page = RenderRun(run);
        if (!storeRefusal)
        {
            await page.Find(".decision-reject").ClickAsync(new MouseEventArgs());
            page.Find("input[maxlength='2048']").Input(OwnerReason);
        }

        var button = page.Find(storeRefusal ? ".decision-accept" : ".decision-reject");
        Assert.False(button.HasAttribute("disabled"));
        var focus = JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Count;
        await button.ClickAsync(new MouseEventArgs());

        Assert.Empty(page.FindAll(".decision-accept, .decision-reject"));
        var invocation = Assert.Single(JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Skip(focus));
        if (!storeRefusal)
        {
            Assert.Empty(page.FindComponents<ProposalCard>());
            AgentWorkbenchPageTests.AssertLastDecisionFocused(page, invocation.Arguments[0]);
            return;
        }

        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        Assert.Equal(AgentStoredProposalStatus.Rejected, OpenCard(page).Status);
        // bUnit leaves the indexed dock reference empty in the rendered markup.
        var dockButtons = Assert.IsAssignableFrom<System.Collections.IDictionary>(
            typeof(AgentWorkbench).GetField("_dockButtons", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(page.Instance));
        var proposalView = Assert.Single(dockButtons.Keys.Cast<object>(), view => view.ToString() == "Proposal");
        var expected = Assert.IsType<ElementReference>(dockButtons[proposalView]);
        var actual = Assert.IsType<ElementReference>(invocation.Arguments[0]);
        Assert.False(string.IsNullOrEmpty(actual.Id));
        Assert.Equal(expected.Id, actual.Id);
    }

    /// <summary>Reads the measured sections before the separate judgment and technical details.</summary>
    [Fact]
    public void Card_Order_IsSwapGoalsGatesUnknownsSourcesThenJudgment()
    {
        using var card = RenderCard(CardProposal());
        var headings = card.FindAll(".proposal-measured h5, .proposal-measured h6, .proposal-judgment h5, article > details summary")
            .Select(heading => heading.TextContent.Trim());

        Assert.Equal(new[] { "Additions", "Removals", "Affected goals", "Gates and required packages (nothing to check)",
            "Unknowns (0)", "Measured evidence", "Evidence sources", "Agent's judgment (not measured)", "Technical details" },
            headings);
        Assert.False(card.Find(".proposal-measured details").HasAttribute("open"));
    }

    /// <summary>Separates the agent's rationale, judgment, trade-offs, and unique citations from measurements.</summary>
    [Fact]
    public void Card_Judgment_IsInSeparateBoxMarkedNotMeasured()
    {
        var proposal = CardProposal("Agent's rationale") with
        {
            QualitativeJudgment = ["A strategic judgment"],
            TradeOffs = ["A trade-off"],
            JudgmentEvidenceSources = ["judgment-only citation"],
            MeasuredEvidence = ["Observed value"],
            EvidenceSources = ["measurement citation"]
        };
        using var card = RenderCard(proposal);

        var judgment = card.Find("section.proposal-judgment");
        Assert.Equal("Agent's judgment (not measured)", judgment.QuerySelector("h5")!.TextContent);
        var measured = card.Find(".proposal-measured").TextContent;
        foreach (var opinion in new[] { "Agent's rationale", "A strategic judgment", "A trade-off", "judgment-only citation" })
        {
            Assert.Contains(opinion, judgment.TextContent);
            Assert.DoesNotContain(opinion, measured);
        }
        Assert.Contains("Observed value", measured);
        Assert.Contains("measurement citation", measured);
    }

    /// <summary>Identifies an unknown strategic goal while keeping its reason with the judgment.</summary>
    [Fact]
    public void Card_UnknownStrategicGoal_IsNamedInUnknownsAndItsReasonOnlyInTheJudgmentBox()
    {
        const string reason = "The strategy needs more playtesting.";
        var proposal = CardProposal() with
        {
            UnknownStrategicGoals = [new("Strategic assessment", AgentDisplayStatus.Unknown, null, null, AgentGoalUnit.None)
                { RowId = "p-preview-goal-0", Detail = reason }],
            QualitativeJudgment = [reason]
        };
        using var card = RenderCard(proposal);

        Assert.Contains("Unknowns (1)", card.Find(".proposal-measured").TextContent);
        Assert.Equal("Strategic assessment: not known. The agent's judgment is below.",
            card.Find("#p-preview-goal-0").TextContent);
        Assert.DoesNotContain(reason, card.Find(".proposal-measured").TextContent);
        Assert.Contains(reason, card.Find(".proposal-judgment").TextContent);
    }

    /// <summary>Explains when the agent supplied neither a judgment nor rationale.</summary>
    [Fact]
    public void Card_NoJudgmentAndNoRationale_SaysAgentGaveNone()
    {
        using var card = RenderCard(CardProposal());

        Assert.Contains("The agent gave no judgment or rationale.", card.Find(".proposal-judgment").TextContent);
    }

    /// <summary>Explains the absence of measured goals when the proposal has a strategic assessment.</summary>
    [Fact]
    public void Card_OnlyStrategicGoals_SaysNoMeasuredGoal()
    {
        var proposal = CardProposal() with { QualitativeJudgment = ["Strategic assessment"] };
        using var card = RenderCard(proposal);

        Assert.Contains("This run has no measured goal.", card.Find(".proposal-measured").TextContent);
        Assert.DoesNotContain("Goal changes unavailable.", card.Markup);
        Assert.Empty(card.FindAll(".proposal-measured table"));
    }

    /// <summary>Shows the empty measured state when the only goal is unknown and strategic.</summary>
    [Fact]
    public void Card_OnlyUnknownStrategicGoal_SaysNoMeasuredGoal()
    {
        var proposal = CardProposal() with
        {
            UnknownStrategicGoals = [new("Strategic assessment", AgentDisplayStatus.Unknown, null, null, AgentGoalUnit.None)]
        };
        using var card = RenderCard(proposal);

        Assert.Contains("This run has no measured goal.", card.Find(".proposal-measured").TextContent);
        Assert.DoesNotContain("Goal changes unavailable.", card.Markup);
    }

    /// <summary>Shows deck-count measurements, target, and result with the stored reason.</summary>
    [Fact]
    public void Card_DeckCountGoal_ShowsBeforeAndAfter()
    {
        var proposal = CardProposal() with
        {
            Goals = [new("Deck count", AgentDisplayStatus.Pass, "99", "100", AgentGoalUnit.Count)
                { Target = "100 to 100; keep", Detail = "The candidate has 100 cards." }]
        };
        using var card = RenderCard(proposal);

        Assert.Equal(new[] { "Goal", "Before", "After", "Sealed target", "Result" },
            card.FindAll("thead th").Select(heading => heading.TextContent));
        var cells = card.FindAll("tbody td");
        Assert.Equal(new[] { "99", "100", "100 to 100; keep" }, cells.Take(3).Select(cell => cell.TextContent));
        Assert.Contains("Pass", cells[3].TextContent);
        Assert.Contains("The candidate has 100 cards.", cells[3].TextContent);
    }

    /// <summary>Labels castability values and target with the sealed unit.</summary>
    [Fact]
    public void Card_CastabilityGoal_ShowsItsUnit()
    {
        var proposal = CardProposal() with
        {
            Goals = [new("Castability", AgentDisplayStatus.Pass, "0.5", "0.8", AgentGoalUnit.PercentagePoints)
                { Target = "increase by at least 0.3; a drop of up to 0.05 is tolerated" }]
        };
        using var card = RenderCard(proposal);

        Assert.Contains("Castability (percentage points)", card.Find("tbody th").TextContent);
        Assert.Equal(new[] { "0.5", "0.8", "increase by at least 0.3; a drop of up to 0.05 is tolerated" },
            card.FindAll("tbody td").Take(3).Select(cell => cell.TextContent));
    }

    /// <summary>Shows the package result and reason even though the evaluator has no numeric values.</summary>
    [Fact]
    public void Card_PackageGoal_ShowsItsReason()
    {
        var proposal = CardProposal() with
        {
            Goals = [new("Required package", AgentDisplayStatus.Fail, null, null, AgentGoalUnit.None)
                { Target = "no fixed target", Detail = "The required package is incomplete." }]
        };
        using var card = RenderCard(proposal);

        var cells = card.FindAll("tbody td");
        Assert.Equal(new[] { "—", "—", "no fixed target" }, cells.Take(3).Select(cell => cell.TextContent));
        Assert.Contains("Fail", cells[3].TextContent);
        Assert.Contains("The required package is incomplete.", cells[3].TextContent);
    }

    /// <summary>Provides focus targets for identified rows and leaves other rows without focus attributes.</summary>
    [Fact]
    public void Card_GoalAndGateRows_HaveTheirRowIdAndAreFocusable()
    {
        var proposal = CardProposal() with
        {
            Goals = [
                new("Deck count", AgentDisplayStatus.Pass, "100", "100", AgentGoalUnit.Count) { RowId = "p-preview-goal-0" },
                new("Deck count", AgentDisplayStatus.Pass, "100", "100", AgentGoalUnit.Count)
            ],
            Gates = [new("Deck size", AgentDisplayStatus.Pass, null, null, AgentGoalUnit.None) { RowId = "p-preview-gate-0" }],
            UnknownStrategicGoals = [new("Strategic assessment", AgentDisplayStatus.Unknown, null, null, AgentGoalUnit.None)
                { RowId = "p-preview-goal-2" }]
        };
        using var card = RenderCard(proposal);

        Assert.Equal("-1", card.Find("tr#p-preview-goal-0").GetAttribute("tabindex"));
        Assert.Equal("-1", card.Find("li#p-preview-gate-0").GetAttribute("tabindex"));
        Assert.Equal("-1", card.Find("li#p-preview-goal-2").GetAttribute("tabindex"));
        var unlinkedRow = Assert.Single(card.FindAll("tbody tr:not([id])"));
        Assert.False(unlinkedRow.HasAttribute("tabindex"));
    }

    /// <summary>Leaves measurements and gates unfocusable when the stored preview ID is invalid.</summary>
    [Fact]
    public void Card_InvalidPreviewId_OmitsGoalAndGateFocusAttributes()
    {
        using var run = CreateRun();
        const string invalidId = "invalid preview id";
        var preview = Store(run, Second);
        var stored = new AgentStoredProposal
        {
            PreviewId = invalidId,
            BlobHash = "stored hash",
            Status = AgentStoredProposalStatus.Pending,
            Preview = preview with
            {
                Id = invalidId,
                Evaluation = preview.Evaluation with
                {
                    Gates = [new AgentEvaluationGate { Status = AgentEvaluationGateStatus.Passed, Reason = "Deck size" }]
                }
            }
        };
        var source = AgentProposalSource.FromStored(stored, new Dictionary<Guid, string>());
        var proposal = AgentProposalViewMapper.MapProposal(source, stored.BaseRevisionId, id => id.ToString());
        using var card = RenderCard(proposal);

        var goal = Assert.Single(card.FindAll(".proposal-measured tbody tr"));
        var gate = Assert.Single(card.FindAll(".proposal-measured li"), row => row.TextContent == "Deck size: Pass");
        Assert.False(goal.HasAttribute("id"));
        Assert.False(goal.HasAttribute("tabindex"));
        Assert.False(gate.HasAttribute("id"));
        Assert.False(gate.HasAttribute("tabindex"));
    }

    /// <summary>Provides a focus target in the unknowns section for an unknown strategic goal.</summary>
    [Fact]
    public void Card_UnknownStrategicGoal_IsFocusableInUnknowns()
    {
        const string rowId = "p-preview-goal-0";
        var proposal = CardProposal() with
        {
            UnknownStrategicGoals = [new("Strategic assessment", AgentDisplayStatus.Unknown, null, null, AgentGoalUnit.None)
                { RowId = rowId }]
        };
        using var card = RenderCard(proposal);

        var row = card.Find($".proposal-measured li#{rowId}");
        Assert.Equal("Unknowns (1)", row.ParentElement!.PreviousElementSibling!.TextContent);
        Assert.Equal("-1", row.GetAttribute("tabindex"));
    }

    /// <summary>Keeps failed and unknown gates and an unknown measured goal visible immediately.</summary>
    [Fact]
    public void Card_FailedOrUnknownRows_AreVisibleWithoutOpeningDetails()
    {
        var proposal = CardProposal() with
        {
            Goals = [new("Castability", AgentDisplayStatus.Unknown, "0.5", null, AgentGoalUnit.PercentagePoints)
                { RowId = "p-preview-goal-0", Detail = "The new value is unavailable." }],
            Gates = [
                new("Deck size", AgentDisplayStatus.Fail, null, null, AgentGoalUnit.None) { RowId = "p-preview-gate-0" },
                new("Bracket", AgentDisplayStatus.Unknown, null, null, AgentGoalUnit.None) { RowId = "p-preview-gate-1" }
            ]
        };
        using var card = RenderCard(proposal);

        Assert.Contains("The new value is unavailable.", card.Find("#p-preview-goal-0").TextContent);
        Assert.Equal("Deck size: Fail", card.Find("#p-preview-gate-0").TextContent);
        Assert.Equal("Bracket: Unknown", card.Find("#p-preview-gate-1").TextContent);
        Assert.Empty(card.FindAll("details #p-preview-goal-0, details #p-preview-gate-0, details #p-preview-gate-1"));
    }

    /// <summary>Shows readable revision labels before the swap and reserves technical ID styling for the disclosure.</summary>
    [Fact]
    public void Card_Revisions_ShowBaseAndCandidateLabels()
    {
        var proposal = CardProposal() with { BaseRevisionLabel = "Revision abc", CandidateRevisionLabel = "Revision def" };
        using var card = RenderCard(proposal);

        var revisions = card.Find("article > .proposal-measured").PreviousElementSibling!;
        Assert.Contains("Base revision: Revision abc", revisions.TextContent);
        Assert.Contains("Candidate revision: Revision def", revisions.TextContent);
        Assert.False(revisions.ClassList.Contains("proposal-id"));
    }

    /// <summary>Displays the rationale and card names as encoded text.</summary>
    [Fact]
    public void Card_RationaleWithMarkup_IsEncoded()
    {
        const string rationale = "<em>Keep this swap</em>";
        var proposal = CardProposal(rationale) with { Adds = [new("<em>New card</em>", 1, AgentZone.MainDeck)] };
        using var card = RenderCard(proposal);

        Assert.Equal(rationale, card.Find(".proposal-judgment p").TextContent);
        Assert.Contains("<em>New card</em>", card.Find(".proposal-measured").TextContent);
        Assert.Empty(card.FindAll("em"));
    }

    /// <summary>Separates adjacent summary parts in the button text, including when there is no badge.</summary>
    [Fact]
    public void List_UnknownBeforeAndSuperseded_SeparatesSummaryParts()
    {
        var proposal = CardProposal() with
        {
            Status = AgentStoredProposalStatus.Superseded,
            GoalsNotKnownBefore = 1,
            SupersededByLabel = "Revision abc"
        };
        using var list = Render<ProposalList>(parameters => parameters.Add(component => component.Proposals, [proposal]));

        Assert.Matches(@"1 not known before\.\s+Superseded by Revision abc", list.Find(".proposal-entry").TextContent);
    }

    /// <summary>Separates the unknown count and New badge from the preceding text.</summary>
    [Fact]
    public void List_UnknownBeforeAndNewBadge_SeparatesSummaryParts()
    {
        var proposal = CardProposal() with { GoalsNotKnownBefore = 1 };
        using var list = Render<ProposalList>(parameters => parameters
            .Add(component => component.Proposals, [proposal])
            .Add(component => component.NewPreviewIds, new HashSet<string> { proposal.PreviewId }));

        Assert.Matches(@"after, of 0\.\s+1 not known before\.\s+New", list.Find(".proposal-entry").TextContent);
    }

    /// <summary>Gives keyboard users a named region for the scrollable decision text.</summary>
    [Fact]
    public void LastDecision_RenderedRegion_IsFocusableAndNamed()
    {
        Services.AddSingleton<TimeProvider>(_clock);
        var decision = new AgentLastDecision(AgentProposalDecisionOutcome.Accepted, _clock.GetUtcNow(), null, [], [], null);
        using var line = Render<LastDecisionLine>(parameters => parameters.Add(component => component.Decision, decision));

        var region = line.Find(".last-decision");
        Assert.Equal("0", region.GetAttribute("tabindex"));
        Assert.Equal("region", region.GetAttribute("role"));
        Assert.Equal("Last decision", region.GetAttribute("aria-label"));
    }

    /// <summary>Ends the accepted decision at the swap summary when the label is absent.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void LastDecision_AcceptedWithoutRevisionLabel_OmitsRevisionSentence(string? label)
    {
        Services.AddSingleton<TimeProvider>(_clock);
        var decision = new AgentLastDecision(AgentProposalDecisionOutcome.Accepted, _clock.GetUtcNow(), null, [], [], label);
        using var line = Render<LastDecisionLine>(parameters => parameters.Add(component => component.Decision, decision));

        var time = AgentRunClockText.FormatLocalTime(decision.DecidedAt, _clock.GetUtcNow(), _clock.LocalTimeZone);
        Assert.Equal($"Accepted at {time}: In: none. Out: none.", line.Find(".last-decision").TextContent);
    }

    private const string FailedGateReason = "Accept is off: 1 failed gate.";
    private const string UnknownGoalReason = "Accept is off: 1 unknown goal.";
    private const string FailedGateAndGoalReason = "Accept is off: 1 failed gate, 1 unknown goal.";
    private const string LimitReason = "No accepted revisions left in this run.";
    private const string DeadlineReason = "The deadline passed at 00:00.";
    private const string FinishedReason = "This run is already finished.";
    private const string SampleReason = "Not connected to the agent";
    private const string IdentityReason = "Studio cannot identify this proposal. Load the run again.";
    private const string ChangedReason = "The run changed or is not loaded. Refresh the page data.";
    private const string InFlightReason = "Another decision for this run is still running.";
    private const string EvaluationReason = "Review required";

    /// <summary>Explains both evaluation blocks in the line immediately above Accept.</summary>
    [Fact]
    public async Task Accept_FailedGateAndUnknownGoal_ShowsOneLineWithCountsAndLinks()
    {
        using var run = CreateRun();
        var agent = await SeedReviewAsync(run, ReviewEvaluation(AgentEvaluationGateStatus.Failed, unknownGoal: true));
        using var page = OpenReview(agent.RunId.ToString());

        var line = AssertDecisionHint(page, ".decision-accept", FailedGateAndGoalReason);
        Assert.Equal(line.Id, page.Find(".decision-accept").PreviousElementSibling?.Id);
        Assert.Equal(new[] { "1 failed gate", "1 unknown goal" }, line.QuerySelectorAll("a").Select(link => link.TextContent));
    }

    /// <summary>Keeps rejection available when an unknown gate blocks acceptance.</summary>
    [Fact]
    public async Task Accept_UnknownGateOnly_IsDisabledAndRejectStaysAvailable()
    {
        using var run = CreateRun();
        var agent = await SeedReviewAsync(run, ReviewEvaluation(AgentEvaluationGateStatus.Unknown));
        using var page = OpenReview(agent.RunId.ToString());

        AssertDecisionHint(page, ".decision-accept", "Accept is off: 1 unknown gate.");
        AssertDecisionHint(page, ".decision-reject", null);
    }

    /// <summary>Links an unknown strategic goal to the focusable row in the unknowns section.</summary>
    [Fact]
    public async Task Accept_UnknownStrategicGoalOnly_CountsItAndLinksToItsRow()
    {
        using var run = CreateRun();
        var agent = await SeedReviewAsync(run, ReviewEvaluation(unknownGoal: true, strategic: true));
        using var page = OpenReview(agent.RunId.ToString());

        var id = Assert.Single(OpenCard(page).UnknownStrategicGoals).RowId;
        Assert.NotNull(id);
        var line = AssertDecisionHint(page, ".decision-accept", UnknownGoalReason);
        Assert.EndsWith($"#{id}", Assert.Single(line.QuerySelectorAll("a")).GetAttribute("href"));
        Assert.Equal("-1", page.Find($"#{id}").GetAttribute("tabindex"));
    }

    /// <summary>Checks that every link resolves to exactly one focusable row.</summary>
    [Fact]
    public async Task Accept_BlockLinks_TargetFocusableRows()
    {
        using var run = CreateRun();
        var agent = await SeedReviewAsync(run, ReviewEvaluation(AgentEvaluationGateStatus.Failed, unknownGoal: true));
        using var page = OpenReview(agent.RunId.ToString());

        var line = AssertDecisionHint(page, ".decision-accept", FailedGateAndGoalReason);
        Assert.Equal(2, line.QuerySelectorAll("a").Length);
        foreach (var link in line.QuerySelectorAll("a"))
        {
            var target = Assert.Single(page.FindAll("#" + LinkDestination(link).Fragment.TrimStart('#')));
            Assert.Equal("-1", target.GetAttribute("tabindex"));
        }
    }

    /// <summary>Requests row focus on count-link activation while preserving the fragment URL.</summary>
    [Theory]
    [InlineData("available")]
    [InlineData("failed")]
    [InlineData("disconnected")]
    public async Task Accept_BlockLinkActivated_RequestsRowFocusAndRetainsHref(string interop)
    {
        const string identifier = "studioVisibility.focusRow";
        using var run = CreateRun();
        var agent = await SeedReviewAsync(run, ReviewEvaluation(AgentEvaluationGateStatus.Failed, unknownGoal: true));
        var focus = JSInterop.SetupVoid(identifier, _ => true);
        switch (interop)
        {
            case "failed":
                focus.SetException(new JSException("Focus script unavailable."));
                break;
            case "disconnected":
                focus.SetException(new JSDisconnectedException("The circuit disconnected."));
                break;
            default:
                focus.SetVoidResult();
                break;
        }

        var runId = agent.RunId.ToString();
        using var page = OpenReview(runId);
        const string selector = ".stage-actions .disabled-control-hint a";
        var links = page.FindAll(selector);
        Assert.Equal(2, links.Count);
        var rowIds = links.Select(link => LinkDestination(link).Fragment[1..]).ToArray();
        for (var index = 0; index < rowIds.Length; index++)
        {
            var href = $"agent-workbench?run={runId}#{rowIds[index]}";
            Assert.Equal(href, page.FindAll(selector)[index].GetAttribute("href"));
            var linkIndex = index;
            await page.InvokeAsync(() => page.FindAll(selector)[linkIndex].ClickAsync(new MouseEventArgs()));
            Assert.Equal(href, page.FindAll(selector)[index].GetAttribute("href"));
        }

        Assert.Equal(rowIds, JSInterop.Invocations[identifier].Select(invocation =>
            Assert.IsType<string>(Assert.Single(invocation.Arguments))));
    }

    /// <summary>Skips row focus when a count link is activated with a modifier or non-left button.</summary>
    [Theory]
    [InlineData(true, false, false, false, 0)]
    [InlineData(false, true, false, false, 0)]
    [InlineData(false, false, true, false, 0)]
    [InlineData(false, false, false, true, 0)]
    [InlineData(false, false, false, false, 1)]
    public async Task Accept_BlockLinkModifiedClick_DoesNotRequestRowFocus(
        bool ctrlKey, bool shiftKey, bool altKey, bool metaKey, int button)
    {
        using var run = CreateRun();
        var agent = await SeedReviewAsync(run, ReviewEvaluation(AgentEvaluationGateStatus.Failed, unknownGoal: true));
        using var page = OpenReview(agent.RunId.ToString());
        var link = page.Find(".stage-actions .disabled-control-hint a");

        await page.InvokeAsync(() => link.ClickAsync(new MouseEventArgs
        {
            CtrlKey = ctrlKey,
            ShiftKey = shiftKey,
            AltKey = altKey,
            MetaKey = metaKey,
            Button = button
        }));

        Assert.Empty(JSInterop.Invocations["studioVisibility.focusRow"]);
    }

    /// <summary>Uses plural wording and links to the first row of each kind.</summary>
    [Fact]
    public async Task Accept_RepeatedEvaluationBlocks_PluralizesCountsAndLinksToFirstRows()
    {
        using var run = CreateRun();
        var failed = ReviewEvaluation(AgentEvaluationGateStatus.Failed, unknownGoal: true);
        var unknown = ReviewEvaluation(AgentEvaluationGateStatus.Unknown);
        var goal = Assert.Single(failed.Goals);
        var evaluation = failed with
        {
            Gates = [.. failed.Gates, .. failed.Gates, .. unknown.Gates, .. unknown.Gates],
            Goals = [goal, goal with { GoalIndex = 1 }]
        };
        var agent = await SeedReviewAsync(run, evaluation);
        using var page = OpenReview(agent.RunId.ToString());

        var line = AssertDecisionHint(page, ".decision-accept", "Accept is off: 2 failed gates, 2 unknown gates, 2 unknown goals.");
        var proposal = OpenCard(page);
        Assert.Equal(new[] { $"#{proposal.Gates[0].RowId}", $"#{proposal.Gates[2].RowId}", $"#{proposal.Goals[0].RowId}" },
            line.QuerySelectorAll("a").Select(link => LinkDestination(link).Fragment));
    }

    /// <summary>Preserves the active run URL when replacing a row fragment.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Accept_BlockLinks_KeepTheRunAndReplaceTheFragment(bool hasFragment)
    {
        using var run = CreateRun();
        var agent = await SeedReviewAsync(run, ReviewEvaluation(AgentEvaluationGateStatus.Failed, unknownGoal: true));
        var runId = agent.RunId.ToString();
        var fragment = "";
        if (hasFragment)
        {
            using var first = OpenReview(runId);
            var line = AssertDecisionHint(first, ".decision-accept", FailedGateAndGoalReason);
            fragment = LinkDestination(line.QuerySelectorAll("a")[0]).Fragment;
        }

        using var page = OpenReview(runId, fragment);
        var links = AssertDecisionHint(page, ".decision-accept", FailedGateAndGoalReason).QuerySelectorAll("a");
        Assert.Equal(2, links.Length);
        Assert.All(links, link =>
        {
            var destination = LinkDestination(link);
            Assert.Equal("/agent-workbench", destination.AbsolutePath);
            Assert.Equal($"?run={runId}", destination.Query);
            Assert.Equal(1, link.GetAttribute("href")!.Count(character => character == '#'));
        });
        if (hasFragment)
        {
            Assert.Equal(fragment, LinkDestination(links[0]).Fragment);
            Assert.NotEqual(fragment, LinkDestination(links[1]).Fragment);
        }
    }

    /// <summary>Gives a failed gate precedence over a spent revision budget.</summary>
    [Fact]
    public async Task Accept_FailedGateAndLimitReached_ShowsTheCounts()
    {
        using var run = CreateRun();
        var agent = await SeedReviewAsync(run, ReviewEvaluation(AgentEvaluationGateStatus.Failed));
        agent.ReportedBudget = SpentRevisions();
        using var page = OpenReview(agent.RunId.ToString());

        AssertDecisionHint(page, ".decision-accept", FailedGateReason);
        AssertDecisionHint(page, ".decision-reject", null);
    }

    /// <summary>Gives acceptance and rejection their respective reasons on a disconnected run.</summary>
    [Fact]
    public void Accept_FailedGateAndNotConnected_ShowsTheCounts()
    {
        using var run = CreateRunWithHardGoal();
        run.Evaluate(run.Preview(adds: [Card(Second)], removes: [Card(First)]), 60, 40, observedAt: _clock.GetUtcNow());
        Connect(run, connected: false);
        using var page = OpenReview(run.RunId);

        AssertDecisionHint(page, ".decision-accept", FailedGateReason);
        AssertDecisionHint(page, ".decision-reject", AgentWorkbenchMessages.AgentSessionOnly);
    }

    /// <summary>Gives a failed gate precedence over a stale base.</summary>
    [Fact]
    public async Task Accept_FailedGateOnStaleBase_ShowsTheCounts()
    {
        using var run = CreateRun();
        var agent = await SeedReviewAsync(run, ReviewEvaluation(AgentEvaluationGateStatus.Failed), stale: true);
        using var page = OpenReview(agent.RunId.ToString());

        Assert.True(OpenCard(page).IsStale);
        AssertDecisionHint(page, ".decision-accept", FailedGateReason);
        AssertDecisionHint(page, ".decision-reject", null);
    }

    /// <summary>Uses the evaluation reason after the counts and run checks pass.</summary>
    [Fact]
    public async Task Accept_EvaluationNotAccepted_ShowsEvaluationReason()
    {
        using var run = CreateRun();
        var agent = await SeedReviewAsync(run, ReviewEvaluation(accepted: false));
        using var page = OpenReview(agent.RunId.ToString());

        AssertDecisionHint(page, ".decision-accept", EvaluationReason);
        AssertDecisionHint(page, ".decision-reject", null);
    }

    /// <summary>Explains a spent revision budget for an otherwise eligible proposal.</summary>
    [Fact]
    public async Task Accept_LimitReached_ShowsLimitReason()
    {
        using var run = CreateRun();
        var agent = await SeedReviewAsync(run, ReviewEvaluation());
        agent.ReportedBudget = SpentRevisions();
        using var page = OpenReview(agent.RunId.ToString());

        AssertDecisionHint(page, ".decision-accept", LimitReason);
    }

    /// <summary>Keeps rejection available when acceptance reaches its budget or deadline.</summary>
    [Theory]
    [InlineData(false, LimitReason)]
    [InlineData(true, DeadlineReason)]
    public async Task Reject_LimitReached_StaysAvailable(bool deadline, string reason)
    {
        using var run = CreateRun();
        var agent = await SeedReviewAsync(run, ReviewEvaluation());
        if (deadline)
        {
            agent.Deadline = _clock.GetUtcNow();
        }
        else
        {
            agent.ReportedBudget = SpentRevisions();
        }

        using var page = OpenReview(agent.RunId.ToString());
        AssertDecisionHint(page, ".decision-accept", reason);
        AssertDecisionHint(page, ".decision-reject", null);
    }

    /// <summary>Explains why a pending Build proposal has no decision controls.</summary>
    [Fact]
    public void BuildRun_OpenPendingCard_SaysItCannotBeDecidedHere()
    {
        using var run = CreateRun(AgentMode.Build);
        var stored = run.Preview(removes: [Card(First)]);
        Connect(run);
        using var page = OpenReview(run.RunId);

        var proposal = OpenCard(page);
        Assert.Equal(stored.Id, proposal.PreviewId);
        Assert.Equal(AgentStoredProposalStatus.Pending, proposal.Status);
        AssertDecisionState(page, "This is a Build run. Its proposals cannot be accepted or rejected here.");
        Assert.Empty(page.FindComponents<AcceptBlockLine>());
    }

    /// <summary>Shows the stored acceptance when a Build proposal was applied elsewhere.</summary>
    [Fact]
    public async Task BuildRun_OpenAppliedCard_ShowsStoredAcceptance()
    {
        using var run = new AgentRunReaderFixture(Deck(98, Card(First)), AgentMode.Build, startTime: _clock.GetUtcNow());
        var stored = run.Preview(adds: [Card(Second)]);
        Connect(run);
        using var page = OpenReview(run.RunId);

        run.Apply(stored);
        await CheckFeedAsync(page);

        var proposal = OpenCard(page);
        Assert.Equal(stored.Id, proposal.PreviewId);
        Assert.Equal(AgentStoredProposalStatus.Applied, proposal.Status);
        AssertDecisionState(page, $"Already accepted at {StoredDecisionTime(run)}.");
    }

    /// <summary>Checks decision availability against the dispatch guard in each run mode.</summary>
    [Theory]
    [InlineData(AgentMode.Trim)]
    [InlineData(AgentMode.Tune)]
    [InlineData(AgentMode.Build)]
    [InlineData(AgentMode.Analyze)]
    public async Task Decision_EachRunMode_EnabledControlsPassDispatchGuard(AgentMode mode)
    {
        using var run = CreateRun();
        Store(run, Second);
        Connect(run);
        var loaded = await Coordinator.LoadAsync(run.RunId);
        Assert.NotNull(loaded);
        var snapshot = loaded with { Run = loaded.Run with { Mode = mode } };
        var proposal = Assert.Single(snapshot.Proposals);
        var (accept, reject) = Coordinator.GetDecisionAvailability(snapshot, proposal, Coordinator.GetLimitState(snapshot));

        Assert.Equal(Coordinator.IsEnabled(snapshot, AgentWorkbenchOperation.Apply, null), accept.Enabled);
        Assert.Equal(mode != AgentMode.Analyze && Coordinator.IsEnabled(snapshot, AgentWorkbenchOperation.Reject, null),
            reject.Enabled);
        Assert.Equal(mode is AgentMode.Trim or AgentMode.Tune, accept.Visible);
        Assert.Equal(accept.Visible, reject.Visible);
        Assert.Equal(accept.Visible, accept.Enabled);
        Assert.Equal(reject.Visible, reject.Enabled);
    }

    /// <summary>Refuses to dispatch decisions with a malformed proposal ID.</summary>
    [Fact]
    public async Task DecisionDispatch_InvalidPreviewId_RefusesBothDecisions()
    {
        using var run = CreateRun();
        Store(run, Second);
        var agent = Connect(run);
        var snapshot = await Coordinator.LoadAsync(run.RunId);
        Assert.NotNull(snapshot);
        Assert.True(Coordinator.IsEnabled(snapshot, AgentWorkbenchOperation.Apply));
        Assert.True(Coordinator.IsEnabled(snapshot, AgentWorkbenchOperation.Reject));
        var proposal = Assert.Single(snapshot.Proposals);
        var invalidProposal = proposal with { PreviewId = "invalid preview id" };
        var invalid = snapshot with { Proposals = [invalidProposal] };
        agent.ApplyOverride = (_, _, _, _) => throw new InvalidOperationException("The proposal service received an invalid Apply.");
        agent.RejectOverride = (_, _, _) => throw new InvalidOperationException("The proposal service received an invalid Reject.");

        var accept = await Coordinator.AcceptAsync(invalid, invalidProposal);
        var reject = await Coordinator.RejectAsync(invalid, invalidProposal, "Review required");
        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, accept.Outcome);
        Assert.Equal(AgentWorkbenchOutcome.MalformedInput, reject.Outcome);
        Assert.Equal(IdentityReason, accept.Message);
        Assert.Equal(IdentityReason, reject.Message);
    }

    /// <summary>Explains incomplete evaluations and rejected evaluations without a reason.</summary>
    [Theory]
    [InlineData(true, "The proposal evaluation is incomplete.")]
    [InlineData(false, "The proposal evaluation was not accepted.")]
    public async Task Accept_IncompleteOrBlankEvaluation_ShowsPolicyReason(bool incomplete, string reason)
    {
        using var run = CreateRun();
        var evaluation = incomplete
            ? ReviewEvaluation() with { TradeOffs = null! }
            : ReviewEvaluation(accepted: false) with { Reason = " " };
        var agent = await SeedReviewAsync(run, evaluation);
        using var page = OpenReview(agent.RunId.ToString());

        AssertDecisionHints(page, reason, null);
    }

    /// <summary>Scopes a rejection draft to the open proposal.</summary>
    [Fact]
    public async Task RejectReason_TypedForOneProposal_IsNotCarriedToAnother()
    {
        using var run = CreateRun();
        var first = Store(run, Second);
        var second = Store(run, Third);
        var agent = Connect(run);
        using var page = RenderRun(run);

        await page.InvokeAsync(() => page.Find($".proposal-entry[data-preview-id='{first.Id}']").Click());
        await ClickDecisionAsync(page, ".decision-reject");
        await page.InvokeAsync(() => page.Find("input[required]").Input("Reason for the first proposal."));

        await page.InvokeAsync(() => page.Find($".proposal-entry[data-preview-id='{second.Id}']").Click());
        await ClickDecisionAsync(page, ".decision-reject");
        Assert.Equal(string.Empty, page.Find("input[required]").GetAttribute("value") ?? string.Empty);
        Assert.Empty(agent.RejectRequests);

        await page.InvokeAsync(() => page.Find("input[required]").Input(OwnerReason));
        await ClickDecisionAsync(page, ".decision-reject");
        var request = Assert.Single(agent.RejectRequests);
        Assert.Equal(second.Id, request.View.PreviewId.Value);
        Assert.Equal(OwnerReason, request.Rationale);
    }

    /// <summary>Blocks both decisions until the current apply completes.</summary>
    [Fact]
    public Task Decision_InFlight_DisablesBothWithReason() => AssertInFlightAsync();

    /// <summary>Blocks both decisions while a rejection is being recorded.</summary>
    [Fact]
    public Task Reject_InFlight_DisablesBothWithReason() => AssertInFlightAsync(reject: true);

    /// <summary>Reports the in-flight decision before reporting an invalid target.</summary>
    [Fact]
    public Task Decision_InFlightAndInvalidIdentity_ShowsInFlightReason() => AssertInFlightAsync(invalidIdentity: true);

    /// <summary>Checks the first visible reason for each condition in the availability rule.</summary>
    [Theory]
    [InlineData("counts", FailedGateReason, null)]
    [InlineData("counts and disconnected", FailedGateReason, AgentWorkbenchMessages.AgentSessionOnly)]
    [InlineData("finished", FinishedReason, FinishedReason)]
    [InlineData("limit", LimitReason, null)]
    [InlineData("sample", SampleReason, SampleReason)]
    [InlineData("disconnected", AgentWorkbenchMessages.AgentSessionOnly, AgentWorkbenchMessages.AgentSessionOnly)]
    [InlineData("unloaded", ChangedReason, ChangedReason)]
    [InlineData("in flight", InFlightReason, InFlightReason)]
    [InlineData("identity", IdentityReason, IdentityReason)]
    [InlineData("stale", "This proposal was made against {0}. The run is now at {1}.", null)]
    [InlineData("evaluation", EvaluationReason, null)]
    public async Task Accept_EveryDisabledState_HasExactlyOneVisibleReason(string scenario, string? accept, string? reject)
    {
        if (scenario == "in flight")
        {
            await AssertInFlightAsync();
            return;
        }

        using var run = scenario == "counts and disconnected" ? CreateRunWithHardGoal() : CreateRun();
        string runId;
        switch (scenario)
        {
            case "sample":
                Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection().Build());
                Services.AddPreviewAgentWorkbench();
                Services.AddSingleton<IAgentProposalService, NotConnectedAgentProposalService>();
                Services.AddScoped<NavRailState>();
                JSInterop.SetupWorkbenchJs();
                runId = "sample-tune";
                break;
            case "counts and disconnected":
                run.Evaluate(run.Preview(adds: [Card(Second)], removes: [Card(First)]), 60, 40, observedAt: _clock.GetUtcNow());
                Connect(run, connected: false);
                runId = run.RunId;
                break;
            case "disconnected":
                Store(run, Second);
                Connect(run, connected: false);
                runId = run.RunId;
                break;
            default:
                var agent = await SeedReviewAsync(run, ReviewEvaluation(
                    scenario == "counts" ? AgentEvaluationGateStatus.Failed : AgentEvaluationGateStatus.Passed,
                    accepted: scenario != "evaluation"), stale: scenario == "stale");
                if (scenario == "finished")
                {
                    agent.ReportedState = AgentWorkbenchRunState.Finalized;
                }
                else if (scenario == "limit")
                {
                    agent.ReportedBudget = SpentRevisions();
                }

                runId = agent.RunId.ToString();
                break;
        }

        using var page = OpenReview(runId);
        var snapshot = Coordinator.GetSnapshot(runId)!;
        if (scenario is "unloaded" or "identity")
        {
            var shown = scenario == "unloaded"
                ? snapshot with { Run = snapshot.Run with { RunId = Guid.NewGuid().ToString() } }
                : snapshot with { CurrentRevisionId = "invalid" };
            var (acceptance, rejection) = Coordinator.GetDecisionAvailability(shown, OpenCard(page),
                Coordinator.GetLimitState(shown));
            using var actions = Render<ProposalActions>(parameters => parameters
                .Add(component => component.Accept, (acceptance.Visible, acceptance.Enabled, acceptance.Block?.Sentence, acceptance.Block?.Links))
                .Add(component => component.Reject, (rejection.Visible, rejection.Enabled, rejection.Block?.Sentence)));
            AssertDecisionHints(actions, accept, reject);
            return;
        }

        if (scenario == "stale")
        {
            accept = string.Format(System.Globalization.CultureInfo.InvariantCulture, accept!,
                OpenCard(page).BaseRevisionLabel, snapshot.Run.CurrentRevisionLabel);
        }

        if (scenario == "counts and disconnected")
        {
            var acceptHint = AssertDecisionHint(page, ".decision-accept", accept);
            var rejectHint = AssertDecisionHint(page, ".decision-reject", reject);
            Assert.NotEqual(acceptHint.Id, rejectHint.Id);
            var link = Assert.Single(acceptHint.QuerySelectorAll("a[href]"));
            var failedGate = Assert.Single(OpenCard(page).Gates, gate => gate.Status == AgentDisplayStatus.Fail);
            Assert.Equal($"#{failedGate.RowId}", LinkDestination(link).Fragment);
            Assert.Empty(rejectHint.QuerySelectorAll("a"));
        }
        else
        {
            AssertDecisionHints(page, accept, reject);
        }
    }

    /// <summary>Shows a visible reason until the owner enters a nonblank rejection reason.</summary>
    [Fact]
    public async Task Reject_OpenFormWithBlankReason_ShowsOneVisibleReason()
    {
        using var run = CreateRun();
        Store(run, Second);
        using var page = Open(run);

        await ClickDecisionAsync(page, ".decision-reject");
        AssertDecisionHint(page, ".decision-reject", "Enter a rejection reason.");

        await page.InvokeAsync(() => page.Find("input[required]").Input("  "));
        AssertDecisionHint(page, ".decision-reject", "Enter a rejection reason.");

        await page.InvokeAsync(() => page.Find("input[required]").Input("A"));
        AssertDecisionHint(page, ".decision-reject", null);
        Assert.DoesNotContain("Enter a rejection reason.", page.Markup);
    }

    /// <summary>Removes the rejection form hint when another caller decides the proposal.</summary>
    [Fact]
    public async Task Reject_OpenBlankFormThenDecidedElsewhere_HasNoReasonHint()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        using var page = Open(run);
        await ClickDecisionAsync(page, ".decision-reject");
        AssertDecisionHint(page, ".decision-reject", "Enter a rejection reason.");

        run.Reject(proposal.Id, OwnerReason);
        await CheckFeedAsync(page);

        Assert.Empty(page.FindAll(".decision-accept, .decision-reject"));
        Assert.DoesNotContain("Enter a rejection reason.", page.Markup);
    }

    /// <summary>Accepts an eligible proposal directly with one click.</summary>
    [Fact]
    public async Task Accept_EligibleProposal_HasNoReasonLineAndOneButton()
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        var agent = Connect(run);
        var calls = 0;
        agent.ApplyOverride = (_, view, context, _) =>
        {
            var preview = view.PreviewId;
            Assert.Equal(proposal.Id, preview.Value);
            calls++;
            run.Apply(proposal);
            return Task.FromResult(AgentWorkbenchResult.Succeeded(context.OperationId, "Accepted"));
        };
        using var page = RenderRun(run);
        AssertDecisionHint(page, ".decision-accept", null);
        Assert.Empty(page.FindComponents<AcceptBlockLine>());

        await ClickDecisionAsync(page, ".decision-accept");

        Assert.Equal(1, calls);
        Assert.Empty(page.FindAll(".decision-accept"));
    }

    private async Task AssertInFlightAsync(bool reject = false, bool invalidIdentity = false)
    {
        using var run = CreateRun();
        Store(run, Second);
        var agent = Connect(run);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.ApplyOverride = (_, _, context, _) => HoldDecisionAsync(context);
        agent.RejectOverride = (_, context, _) => HoldDecisionAsync(context);
        using var page = RenderRun(run);
        AssertDecisionHint(page, ".decision-accept", null);
        if (reject)
        {
            await ClickDecisionAsync(page, ".decision-reject");
            await page.InvokeAsync(() => page.Find("input[required]").Input(OwnerReason));
        }

        var click = ClickDecisionAsync(page, reject ? ".decision-reject" : ".decision-accept");
        try
        {
            await Task.WhenAny(started.Task, click);
            Assert.True(started.Task.IsCompletedSuccessfully, "The decision service was never called.");
            await page.InvokeAsync(() =>
            {
                AssertDecisionHints(page, InFlightReason, InFlightReason);
                if (invalidIdentity)
                {
                    var snapshot = Snapshot(run);
                    var proposal = Assert.Single(snapshot.Proposals);
                    var invalid = proposal with { PreviewId = "invalid" };
                    var (accept, rejection) = Coordinator.GetDecisionAvailability(snapshot, invalid,
                        Coordinator.GetLimitState(snapshot));
                    Assert.Equal(InFlightReason, accept.Block?.Sentence);
                    Assert.Equal(InFlightReason, rejection.Block?.Sentence);
                }
            });
        }
        finally
        {
            release.SetResult();
            await click;
        }

        Assert.DoesNotContain(InFlightReason, page.Markup);
        AssertDecisionHint(page, ".decision-accept", null);
        AssertDecisionHint(page, ".decision-reject", null);

        async Task<AgentWorkbenchResult> HoldDecisionAsync(AgentWorkbenchOperationContext context)
        {
            started.SetResult();
            await release.Task;
            return AgentWorkbenchResult.ExecutionFailure(context.OperationId, "Test leaves the proposal open.");
        }
    }

    private AgentWorkbenchCoordinator Coordinator => Services.GetRequiredService<AgentWorkbenchCoordinator>();

    private async Task<FakeAgentServices> SeedReviewAsync(AgentRunReaderFixture run, AgentEvaluationResult evaluation, bool stale = false)
    {
        var agent = Connect(run);
        agent.RunId = Guid.NewGuid();
        agent.PreviewEvaluation = evaluation;
        await Coordinator.LoadAsync(agent.RunId.ToString());
        await Coordinator.PreviewAsync(new()
        {
            RunId = agent.RunId,
            ChangeSet = new() { BaseRevisionId = stale ? agent.HistoricalRevisionId : agent.CurrentRevisionId }
        });
        return agent;
    }

    private IRenderedComponent<AgentWorkbench> OpenReview(string runId, string fragment = "")
    {
        var page = RenderRun(runId, fragment);
        if (page.FindComponents<ProposalCard>().Count == 0)
        {
            var proposal = page.FindAll(".stage-dock button").Single(button =>
                button.TextContent.Trim().StartsWith("Proposal (", StringComparison.Ordinal));
            AgentWorkbenchPageTests.ClickAndWait(proposal);
        }

        return page;
    }

    private AgentRunReaderFixture CreateRunWithHardGoal() =>
        new(Deck(100, Card(First)), AgentMode.Tune,
            goals: [new AgentGoal { Kind = AgentGoalKind.Castability, Unit = AgentGoalUnit.PercentagePoints, IsHard = true, Floor = 50 }],
            startTime: _clock.GetUtcNow());

    private static AgentEvaluationResult ReviewEvaluation(AgentEvaluationGateStatus gate = AgentEvaluationGateStatus.Passed,
        bool unknownGoal = false, bool strategic = false, bool accepted = true) =>
        new()
        {
            Decision = accepted ? AgentEvaluationDecision.Accepted : AgentEvaluationDecision.Rejected,
            Reason = EvaluationReason,
            Gates = [new() { Status = gate, Reason = "Required gate" }],
            Goals = unknownGoal
                ? [new() { GoalIndex = 0, Goal = new() { Kind = strategic ? AgentGoalKind.StrategicAssessment : AgentGoalKind.Castability },
                    Status = AgentGoalEvaluationStatus.Unknown, Reason = "No evidence" }]
                : []
        };

    private static AgentBudgetSnapshot SpentRevisions() =>
        new()
        {
            Observations = new() { Limit = 3, Remaining = 3 },
            Proposals = new() { Limit = 3, Remaining = 3 },
            AcceptedRevisions = new() { Limit = 1, Used = 1, Exhausted = true }
        };

    private Uri LinkDestination(IElement link) =>
        new(new Uri(Services.GetRequiredService<NavigationManager>().BaseUri), link.GetAttribute("href")!);

    private string StoredDecisionTime(AgentRunReaderFixture run) =>
        AgentRunClockText.FormatLocalTime(Assert.Single(run.State.Decisions).RecordedAt, _clock.GetUtcNow(), _clock.LocalTimeZone);

    private static void AssertDecisionState(IRenderedComponent<AgentWorkbench> page, string expected)
    {
        Assert.Equal(expected, Assert.Single(page.FindAll(".stage-actions .proposal-decision-state")).TextContent.Trim());
        Assert.Empty(page.FindAll(".decision-accept, .decision-reject"));
    }

    private static Task ClickDecisionAsync(IRenderedComponent<AgentWorkbench> page, string selector) =>
        page.InvokeAsync(() => page.Find(selector).ClickAsync(new MouseEventArgs()));

    private static void AssertDecisionHints<TComponent>(IRenderedComponent<TComponent> page, string? accept, string? reject)
        where TComponent : IComponent
    {
        var acceptLine = AssertDecisionHint(page, ".decision-accept", accept);
        var rejectLine = AssertDecisionHint(page, ".decision-reject", reject);
        if (accept is not null && reject is not null)
        {
            Assert.Equal(accept == reject, acceptLine.Id == rejectLine.Id);
        }
    }

    private static IElement AssertDecisionHint<TComponent>(IRenderedComponent<TComponent> page, string selector, string? expected)
        where TComponent : IComponent
    {
        var button = Assert.Single(page.FindAll(selector));
        Assert.Equal(expected is not null, button.HasAttribute("disabled"));
        if (expected is null)
        {
            Assert.False(button.HasAttribute("aria-describedby"));
            return button;
        }

        var id = button.GetAttribute("aria-describedby");
        Assert.False(string.IsNullOrWhiteSpace(id));
        var hint = Assert.Single(page.FindAll($"#{id}"));
        Assert.Equal(expected, string.Join(" ", hint.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        Assert.Contains("disabled-control-hint", hint.ClassList);
        Assert.DoesNotContain("visually-hidden", hint.ClassList);
        Assert.False(hint.HasAttribute("hidden"));
        return hint;
    }

    private static AgentWorkbenchProposal CardProposal(string rationale = "") =>
        new("preview", "base", "candidate", [], [], true, false, AgentDisplayStatus.Pass, rationale);

    private IRenderedComponent<ProposalCard> RenderCard(AgentWorkbenchProposal proposal) =>
        Render<ProposalCard>(parameters => parameters.Add(component => component.Proposal, proposal));

    private AgentRunReaderFixture CreateRun(AgentMode mode = AgentMode.Tune) =>
        new(Deck(100, Card(First)), mode,
            goals: [new AgentGoal { Kind = AgentGoalKind.Castability, Unit = AgentGoalUnit.PercentagePoints }],
            startTime: _clock.GetUtcNow());

    private AgentRevisionPreview Store(AgentRunReaderFixture run, Guid added) =>
        run.Evaluate(run.Preview(adds: [Card(added)], removes: [Card(First)]), 40, 60, observedAt: _clock.GetUtcNow());

    private static AgentRevisionPreview StoreNextRound(AgentRunReaderFixture run) =>
        run.Preview(adds: [Card(First)], removes: [Card(Second)]);

    private static AgentErrorCode? RefuseApply(AgentRunReaderFixture run, AgentRevisionPreview proposal)
    {
        run.AdvancePastDeadline();
        return run.TryApply(proposal).Error;
    }

    private FakeAgentServices Connect(AgentRunReaderFixture run, bool connected = true)
    {
        var state = run.State;
        var agent = new FakeAgentServices(state.RunSpec.Mode)
        {
            RunId = run.RunGuid,
            CurrentRevisionId = state.CurrentRevisionId,
            Deadline = state.RunSpec.Authorization.Budget.Deadline
        };
        Services.AddStoreBackedAgentWorkbench(run.Root);
        Services.AddSingleton<IAgentRunService>(agent);
        if (connected)
        {
            Services.AddSingleton<IAgentProposalService>(agent);
        }
        else
        {
            Services.AddSingleton<IAgentProposalService, NotConnectedAgentProposalService>();
        }
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddScoped<NavRailState>();
        JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true).SetVoidResult();
        return agent;
    }

    private IRenderedComponent<AgentWorkbench> Open(AgentRunReaderFixture run)
    {
        Connect(run);
        return RenderRun(run);
    }

    private IRenderedComponent<AgentWorkbench> RenderRun(AgentRunReaderFixture run) => RenderRun(run.RunId);

    private IRenderedComponent<AgentWorkbench> RenderRun(string runId, string fragment = "")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/agent-workbench?run={runId}{fragment}");
        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);
        return page;
    }

    private AgentWorkbenchSnapshot Snapshot(AgentRunReaderFixture run) =>
        Services.GetRequiredService<AgentWorkbenchCoordinator>().GetSnapshot(run.RunId)!;

    private static async Task CheckFeedAsync(IRenderedComponent<AgentWorkbench> page)
    {
        var poller = (AgentRunFeedPoller)typeof(AgentWorkbench).GetField("_feedPoller", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(page.Instance)!;
        await poller.CheckNowAsync();
        await page.InvokeAsync(() => { });
    }

    private static AgentWorkbenchProposal OpenCard(IRenderedComponent<AgentWorkbench> page) =>
        Assert.Single(page.FindComponents<ProposalCard>()).Instance.Proposal;

    private static IElement ProposalDock(IRenderedComponent<AgentWorkbench> page) =>
        Assert.Single(page.FindAll(".stage-dock button"), button => button.TextContent.TrimStart().StartsWith("Proposal (", StringComparison.Ordinal));

    private static IElement Entry(IRenderedComponent<AgentWorkbench> page, string id) =>
        Assert.Single(page.FindAll(".proposal-entry"), entry => entry.GetAttribute("data-preview-id") == id);
}
