using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.Tests.Agent;
using DeckFlow.Core.Exporting;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.Services.Agent;
using DeckFlow.Studio.Shared.Agent;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using static DeckFlow.Core.Tests.Agent.AgentRunReaderFixture;

namespace DeckFlow.Studio.Tests;

/// <summary>Exercises the conversation, review, history, and export panels.</summary>
public sealed class AgentWorkbenchPartTwoTests : BunitContext
{
    private static readonly DateTimeOffset Date = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly AgentWorkbenchSnapshot Empty = new(false,
        new("run", "Fixture run", ["Commander"], AgentMode.Tune, "Revision 01", 1, 100, "Active",
            "Local", "Supervised", AgentPoolMode.OriginalOnly), [], [], [], [], [], [], []);

    /// <summary>Checks safe rendering, the collapsed developer view, and suggestion callbacks.</summary>
    [Fact]
    public void ConversationRendersTextAndRaisesSuggestion()
    {
        string? sent = null;
        var panel = Render<AgentConversation>(parameters => parameters.Add(x => x.Snapshot, Empty with
        {
            Messages = [new("Owner", "<b>hello</b>", Date, AgentConversationKind.Message),
                new("Workbench", "Three results", Date, AgentConversationKind.ToolSummary)],
            TurnState = "Failed"
        }).Add(x => x.OnMessage, (string message) => { sent = message; }));

        Assert.Contains("<b>hello</b>", panel.Find("ol").TextContent);
        Assert.Empty(panel.FindAll("ol b"));
        Assert.Contains("Three results", panel.Find("dd").TextContent);
        Assert.Contains("Failed", panel.Markup);
        Assert.False(panel.Find("details").HasAttribute("open"));
        panel.FindAll("button").Single(button => button.TextContent == "Diagnose weaknesses").Click();
        Assert.Equal("Diagnose weaknesses", sent);
    }

    /// <summary>Clears the draft when the send callback confirms success.</summary>
    [Fact]
    public void ConfirmedSendClearsDraft()
    {
        string? sent = null;
        var panel = Render<AgentConversation>(p => p.Add(x => x.Snapshot, Empty)
            .Add(x => x.OnSend, ((string Text, Action ConfirmSent) submission) =>
            {
                sent = submission.Text;
                submission.ConfirmSent();
            }));

        panel.Find("#workbench-message").Input("Send this draft");
        panel.FindAll("button").Single(button => button.TextContent == "Send").Click();

        Assert.Equal("Send this draft", sent);
        Assert.Equal("", ((AngleSharp.Html.Dom.IHtmlTextAreaElement)panel.Find("#workbench-message")).Value);
    }

    /// <summary>Shows when no conversation entries are present.</summary>
    [Fact]
    public void ConversationHasAnEmptyState()
    {
        Assert.Contains("No conversation messages", Render<AgentConversation>(p => p.Add(x => x.Snapshot, Empty)).Markup);
    }

    /// <summary>Shows review data in separate groups and excludes Analyze acceptance.</summary>
    [Fact]
    public void Card_AnalyzeProposal_SeparatesEvidenceAndOmitsAccept()
    {
        var proposal = new AgentWorkbenchProposal("preview", "base", "candidate",
            [new("Card A", 2, AgentZone.MainDeck)], [new("Card B", 1, AgentZone.MainDeck)],
            false, true, AgentDisplayStatus.Unknown, "Rationale")
        {
            MeasuredEvidence = ["Measured value"],
            QualitativeJudgment = ["Strategic judgment"],
            EvidenceSources = ["Observation source"],
            Unknowns = ["Missing evidence"]
        };
        using var panel = Render<ProposalCard>(p => p.Add(x => x.Proposal, proposal)
            .Add(x => x.Analyze, true));

        Assert.Contains("saved alternative version", panel.Find("h4").TextContent);
        Assert.Contains("Stale", panel.Markup);
        Assert.Contains("2 × Card A (Main deck)", panel.Find("article").TextContent);
        Assert.Empty(panel.FindAll("button"));
        var evidence = panel.Find(".proposal-measured details");
        Assert.Equal("Evidence (2)", evidence.QuerySelector("summary")!.TextContent);
        foreach (var (heading, value) in new[] { ("Measured evidence", "Measured value"),
            ("Evidence sources", "Observation source") })
        {
            var group = evidence.QuerySelectorAll("h6").Single(title => title.TextContent == heading);
            Assert.Equal(value, group.NextElementSibling!.QuerySelector("li")!.TextContent);
        }
        Assert.Equal("Strategic judgment", panel.Find(".proposal-judgment li").TextContent);
        Assert.Contains("Missing evidence", panel.Find(".proposal-measured").TextContent);
    }

    /// <summary>Reports when a proposal contains no changes or evidence.</summary>
    [Fact]
    public void Card_EmptyGroups_ShowsMissingInformation()
    {
        using var panel = Render<ProposalCard>(p => p.Add(x => x.Proposal, new AgentWorkbenchProposal(
            "preview", "base", "candidate", [], [], false, false, AgentDisplayStatus.Unknown, "")));
        Assert.Contains("No card changes reported", panel.Markup);
        Assert.Contains("Goal changes unavailable", panel.Markup);
        var evidence = panel.Find(".proposal-measured details");
        Assert.False(evidence.HasAttribute("open"));
        Assert.Contains("No information reported.", evidence.TextContent);
        Assert.Contains("Unknowns (0)", panel.Find(".proposal-measured").TextContent);
        Assert.Contains("Gates and required packages (nothing to check)", panel.Find(".proposal-measured").TextContent);
        Assert.Contains("The agent gave no judgment or rationale.", panel.Find(".proposal-judgment").TextContent);
    }

    /// <summary>Keeps evidence and technical identifiers in collapsed disclosures.</summary>
    [Fact]
    public void Card_Disclosures_KeepsTechnicalIdsInLastDisclosure()
    {
        var proposal = new AgentWorkbenchProposal("preview", "base", "candidate", [], [],
            false, true, AgentDisplayStatus.Pass, "Rationale")
        {
            Unknowns = ["Missing evidence"]
        };
        using var panel = Render<ProposalCard>(p => p.Add(x => x.Proposal, proposal));

        var disclosures = panel.FindAll("article details");
        Assert.Equal(new[] { "Evidence (0)", "Technical details" },
            disclosures.Select(details => details.QuerySelector("summary")!.TextContent.Trim()));
        Assert.Contains("Missing evidence", panel.Find(".proposal-measured").TextContent);
        Assert.All(disclosures, details => Assert.False(details.HasAttribute("open")));
        Assert.Equal(3, disclosures[^1].QuerySelectorAll(".proposal-id").Length);
        Assert.Equal(3, panel.FindAll(".proposal-id").Count);
    }

    /// <summary>Omits decision buttons for an Analyze proposal even when Accept would be enabled.</summary>
    [Fact]
    public void Actions_AnalyzeWithAcceptEnabled_OmitsDecisionButtons()
    {
        using var run = new AgentRunReaderFixture(Deck(100, Card(First)), AgentMode.Analyze);
        run.Preview(adds: [Card(Second)], removes: [Card(First)]);
        var agent = new FakeAgentServices(AgentMode.Analyze)
        {
            RunId = run.RunGuid,
            CurrentRevisionId = run.State.CurrentRevisionId,
            Deadline = run.State.RunSpec.Authorization.Budget.Deadline
        };
        Services.AddStoreBackedAgentWorkbench(run.Root);
        Services.AddSingleton<IAgentRunService>(agent);
        Services.AddSingleton<IAgentProposalService>(agent);
        Services.AddSingleton<TimeProvider>(new ManualAgentTimeProvider());
        Services.AddScoped<NavRailState>();
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/agent-workbench?run={run.RunId}");
        using var page = Render<AgentWorkbench>();
        AgentWorkbenchPageTests.WaitForWorkbenchLoad(page);

        var coordinator = Services.GetRequiredService<AgentWorkbenchCoordinator>();
        var snapshot = coordinator.GetSnapshot(run.RunId)!;
        var proposal = Assert.Single(snapshot.Proposals) with { IsEligible = true };
        var (accept, reject) = coordinator.GetDecisionAvailability(snapshot, proposal, coordinator.GetLimitState(snapshot));
        Assert.False(accept.Visible);
        Assert.False(accept.Enabled);
        Assert.False(reject.Visible);
        Assert.False(reject.Enabled);
        Assert.Single(page.FindComponents<ProposalCard>());
        Assert.Empty(page.FindAll("button.decision-accept, button.decision-reject"));
    }

    /// <summary>Shows Accept and focuses the required reason when Reject is revealed.</summary>
    [Fact]
    public void Actions_RejectRevealed_RequiresReasonAndReportsIt()
    {
        var focus = JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true);
        focus.SetVoidResult();
        string? reason = null;
        IRenderedComponent<ProposalActions> panel = null!;
        using var rendered = panel = Render<ProposalActions>(p => p.Add(x => x.Accept, (true, true, null, null))
            .Add(x => x.Reject, (true, true, null)).Add(x => x.Compare, (true, true))
            .Add(x => x.Explanation, (true, true)).Add(x => x.Observe, (true, true))
            .Add(x => x.OnReject, (string value) => { reason = value; })
            .Add(x => x.IsRejectOpenChanged, open => panel.Render(p => p.Add(x => x.IsRejectOpen, open)))
            .Add(x => x.RejectReasonChanged, value => panel.Render(p => p.Add(x => x.RejectReason, value))));

        Assert.Equal("Accept", Assert.Single(panel.FindAll(".decision-accept")).TextContent);
        Assert.Empty(panel.FindAll("input"));
        var reveal = panel.Find(".decision-reject");
        Assert.Equal("Reject…", reveal.TextContent);
        reveal.Click();
        Assert.Single(focus.Invocations);
        var input = panel.Find("input[required]");
        Assert.Equal("2048", input.GetAttribute("maxlength"));
        var confirm = panel.Find(".decision-reject");
        Assert.Equal("Reject", confirm.TextContent);
        Assert.True(confirm.HasAttribute("disabled"));
        confirm.Click();
        Assert.Null(reason);

        panel.Find("input[required]").Input("Keep the current revision");
        confirm = panel.Find(".decision-reject");
        Assert.False(confirm.HasAttribute("disabled"));
        confirm.Click();
        Assert.Equal("Keep the current revision", reason);
    }

    /// <summary>Sorts activity and displays failure and cancellation in words.</summary>
    [Fact]
    public void ActivityShowsNewestFirst()
    {
        var panel = Render<RunActivity>(p => p.Add(x => x.Entries, new AgentActivityEntry[]
        {
            new() { Operation = "Observe", State = "Cancelled", Time = Date },
            new() { Operation = "Preview", State = "Failed", Time = Date.AddMinutes(1), Outcome = "Unavailable" }
        }));

        var entries = panel.FindAll("li");
        Assert.Contains("Preview", entries[0].TextContent);
        Assert.Contains("Failed", entries[0].TextContent);
        Assert.Contains("Unavailable", entries[0].TextContent);
        Assert.Contains("Cancelled", entries[1].TextContent);
        Assert.Contains("No run activity", Render<RunActivity>().Markup);
    }

    [Fact]
    public void RunActivity_Empty_ExplainsAgentSessionStepsAreHidden()
    {
        var panel = Render<RunActivity>();

        Assert.Contains("No run activity.", panel.Markup);
        Assert.Contains("not shown here yet", panel.Markup);
    }

    /// <summary>Checks mode-specific revision structure, selection, and rollback.</summary>
    /// <param name="analyze">Whether to render the lineage tree.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TimelineShowsRevisionMarkersAndLayout(bool analyze)
    {
        string? selected = null;
        var panel = Render<RevisionTimeline>(p => p.Add(x => x.Revisions, new AgentRevisionEntry[]
        {
            new("base", "Original", null, Date),
            new("child", "Variant", "base", Date.AddMinutes(1))
        }).Add(x => x.Analyze, analyze).Add(x => x.Current, "base").Add(x => x.Selected, "child")
            .Add(x => x.Rollback, (true, true)).Add(x => x.OnSelect, (string id) => { selected = id; }));

        Assert.Equal(analyze, panel.FindAll("li > ul").Count > 0);
        Assert.Equal(!analyze, panel.FindAll(".revision-history-list > ul").Count > 0);
        Assert.Equal(!analyze, panel.FindAll("button").Any(button => button.TextContent == "Rollback"));
        Assert.Contains("Current", panel.Markup);
        var selection = panel.Find("button[aria-pressed=true]");
        Assert.Contains("Selected", selection.TextContent);
        selection.Click();
        Assert.Equal("child", selected);
        Assert.Contains("No revisions", Render<RevisionTimeline>().Markup);
    }

    /// <summary>Shows the engine relationship without a total score.</summary>
    /// <param name="relation">The engine comparison relationship.</param>
    /// <param name="label">The expected display label.</param>
    [Theory]
    [InlineData(AgentAnalyzeRankingRelation.Tied, "Tie")]
    [InlineData(AgentAnalyzeRankingRelation.Incomparable, "Not comparable")]
    public void ComparisonShowsEngineResult(AgentAnalyzeRankingRelation relation, string label)
    {
        var panel = Render<RevisionComparison>(p => p.Add(x => x.Comparison, new AgentRevisionComparison
        {
            First = "Alpha",
            Second = "Beta",
            Relation = relation,
            Adds = [new("Card A", 2, AgentZone.MainDeck)],
            Goals = [new("Mana", AgentDisplayStatus.Pass, "60", "70", AgentGoalUnit.PercentagePoints)],
            Legality = ["Alpha legality"],
            RequiredPackages = ["Package preserved"],
            BracketEvidence = ["Bracket unknown"],
            TradeOffs = ["Later interaction"]
        }));

        Assert.Contains(label, panel.FindAll("p").Select(element => element.TextContent));
        Assert.DoesNotContain("score", panel.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Alpha → Beta", panel.Markup);
        Assert.Contains("Package preserved", panel.Markup);
        Assert.Contains("No revision comparison", Render<RevisionComparison>().Markup);
    }

    /// <summary>Checks the commander section and mainboard text against the CLI's exporter.</summary>
    [Fact]
    public void RevisionExportsMoxfieldCommanderAndMainboard()
    {
        var revision = new AgentRevisionExport
        {
            Deck =
            [
                new("Swamp", 2, AgentZone.MainDeck, "", "", false, false, false),
                new("Kenrith, the Returned King", 1, AgentZone.CommandZone, "", "", false, false, false),
                new("Island", 3, AgentZone.MainDeck, "", "", false, false, false)
            ]
        };

        var expected = string.Join(Environment.NewLine,
            "Commander:", "1 Kenrith, the Returned King", "", "3 Island", "2 Swamp");
        var entries = new List<DeckEntry>
        {
            new()
            {
                Name = "Swamp",
                NormalizedName = CardNormalizer.Normalize("Swamp"),
                Quantity = 2,
                Board = "mainboard"
            },
            new()
            {
                Name = "Kenrith, the Returned King",
                NormalizedName = CardNormalizer.Normalize("Kenrith, the Returned King"),
                Quantity = 1,
                Board = "commander"
            },
            new()
            {
                Name = "Island",
                NormalizedName = CardNormalizer.Normalize("Island"),
                Quantity = 3,
                Board = "mainboard"
            }
        };

        var text = revision.GetMoxfieldText();
        Assert.Equal(expected, text);
        Assert.Equal(MoxfieldTextExporter.ToText(entries, includeCommanderSection: true), text);
    }

    /// <summary>Checks that an empty revision exports without a heading.</summary>
    [Fact]
    public void EmptyRevisionExportsEmptyMoxfieldText()
    {
        Assert.Equal(string.Empty, new AgentRevisionExport().GetMoxfieldText());
    }

    /// <summary>Checks that a leading number in a card name stays separate from the quantity.</summary>
    [Fact]
    public void RevisionExportsMoxfieldNameStartingWithNumber()
    {
        var revision = new AgentRevisionExport
        {
            Deck = [new("1996 World Champion", 1, AgentZone.MainDeck, "", "", false, false, false)]
        };

        Assert.Equal("1 1996 World Champion", revision.GetMoxfieldText());
    }

    /// <summary>Checks that export preserves the stored face separator.</summary>
    [Fact]
    public void RevisionExportsDoubleFacedNameExactlyAsStored()
    {
        const string name = "Delver of Secrets // Insectile Aberration";
        var revision = new AgentRevisionExport
        {
            Deck = [new(name, 1, AgentZone.MainDeck, "", "", false, false, false)]
        };

        Assert.Equal("1 Delver of Secrets // Insectile Aberration", revision.GetMoxfieldText());
    }

    [Theory]
    [InlineData(AgentDisplayStatus.Pass, false)]
    [InlineData(AgentDisplayStatus.Provisional, true)]
    public void Render_PassOrProvisionalStatus_ShowsWarningOnlyForProvisional(AgentDisplayStatus status, bool showsWarning)
    {
        JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true).SetVoidResult();
        var panel = Render<ExportDialog>(p => p.Add(x => x.Revision, new AgentRevisionExport
        {
            RevisionId = "variant",
            Status = status
        }));

        Assert.Contains($"Status: {status}", panel.Markup);
        Assert.Equal(showsWarning, panel.Markup.Contains("Validation is incomplete or has failed", StringComparison.Ordinal));
    }

    /// <summary>Shows one accessible Moxfield export as escaped text with validation warnings.</summary>
    /// <param name="status">The qualification associated with the revision.</param>
    [Theory]
    [InlineData(AgentDisplayStatus.Provisional)]
    [InlineData(AgentDisplayStatus.Fail)]
    public void ExportShowsReadOnlyQualifiedDeck(AgentDisplayStatus status)
    {
        JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true).SetVoidResult();
        var panel = Render<ExportDialog>(p => p.Add(x => x.Revision, new AgentRevisionExport
        {
            RevisionId = "variant",
            Status = status,
            EvidenceGaps = ["Missing bracket evidence"],
            UnmetGoals = ["Mana consistency"],
            Deck = [new("</textarea><b>Card</b>", 2, AgentZone.MainDeck, "", "", false, false, false)]
        }));

        Assert.Empty(panel.FindAll("#workbench-export-format"));
        var textarea = panel.Find("#workbench-export-text");
        Assert.True(textarea.HasAttribute("readonly"));
        Assert.Equal("2 </textarea><b>Card</b>", textarea.TextContent);
        Assert.Equal("Moxfield import text", panel.Find("label[for='workbench-export-text']").TextContent);
        Assert.Empty(panel.FindAll("b"));
        Assert.Contains(status.ToString(), panel.Markup);
        Assert.Contains("Missing bracket evidence", panel.Markup);
        Assert.Contains("Mana consistency", panel.Markup);
        Assert.DoesNotContain("verified", panel.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("final", panel.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("best", panel.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("decklist unavailable", Render<ExportDialog>().Markup);
    }
}
