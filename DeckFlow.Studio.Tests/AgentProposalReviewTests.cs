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
using Microsoft.Extensions.DependencyInjection;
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

    /// <summary>Opening a superseded sibling does not render decision buttons.</summary>
    [Fact]
    public async Task List_SiblingOpened_HasNoAcceptAndNoReject()
    {
        using var run = CreateRun();
        var accepted = Store(run, Second);
        var sibling = Store(run, Third);
        run.Apply(accepted);
        using var page = Open(run);

        await Entry(page, sibling.Id).ClickAsync(new MouseEventArgs());

        Assert.Equal(sibling.Id, OpenCard(page).PreviewId);
        Assert.Empty(page.FindAll(".decision-accept"));
        Assert.Empty(page.FindAll(".decision-reject"));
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

    /// <summary>Moves focus to Proposal when either a rejection or a refusal hides the active button.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Decision_CardStaysOpen_MovesFocusToTheDock(bool storeRefusal)
    {
        using var run = CreateRun();
        var proposal = Store(run, Second);
        var agent = Connect(run);
        agent.ApplyOverride = (_, id, context, _) =>
        {
            Assert.Equal(proposal.Id, id.Value);
            Assert.Equal(AgentErrorCode.DeadlineExpired, RefuseApply(run, proposal));
            return Task.FromResult(AgentWorkbenchResult.ExecutionFailure(context.OperationId, "Refused"));
        };
        agent.RejectOverride = (request, context, _) =>
        {
            Assert.Equal(proposal.Id, request.PreviewId.Value);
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

        Assert.Equal(proposal.Id, OpenCard(page).PreviewId);
        Assert.Equal(AgentStoredProposalStatus.Rejected, OpenCard(page).Status);
        Assert.Empty(page.FindAll(".decision-accept, .decision-reject"));
        var invocation = Assert.Single(JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Skip(focus));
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

    private FakeAgentServices Connect(AgentRunReaderFixture run)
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
        Services.AddSingleton<IAgentProposalService>(agent);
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

    private IRenderedComponent<AgentWorkbench> RenderRun(AgentRunReaderFixture run)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/agent-workbench?run={run.RunId}");
        var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);
        return page;
    }

    private AgentWorkbenchSnapshot Snapshot(AgentRunReaderFixture run) =>
        Services.GetRequiredService<AgentWorkbenchCoordinator>().GetSnapshot(run.RunId)!;

    private static Task CheckFeedAsync(IRenderedComponent<AgentWorkbench> page) =>
        ((AgentRunFeedPoller)typeof(AgentWorkbench).GetField("_feedPoller", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(page.Instance)!).CheckNowAsync();

    private static AgentWorkbenchProposal OpenCard(IRenderedComponent<AgentWorkbench> page) =>
        Assert.Single(page.FindComponents<ProposalCard>()).Instance.Proposal;

    private static IElement ProposalDock(IRenderedComponent<AgentWorkbench> page) =>
        Assert.Single(page.FindAll(".stage-dock button"), button => button.TextContent.TrimStart().StartsWith("Proposal (", StringComparison.Ordinal));

    private static IElement Entry(IRenderedComponent<AgentWorkbench> page, string id) =>
        Assert.Single(page.FindAll(".proposal-entry"), entry => entry.GetAttribute("data-preview-id") == id);
}
