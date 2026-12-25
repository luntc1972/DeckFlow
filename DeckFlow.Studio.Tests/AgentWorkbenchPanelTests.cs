using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Shared.Agent;
using DeckFlow.Studio.ViewModels.Agent;
using Microsoft.Extensions.DependencyInjection;
using AgentRunSummary = DeckFlow.Studio.Models.Agent.AgentRunSummary;

namespace DeckFlow.Studio.Tests;

/// <summary>Checks the run, deck, and evaluation Workbench panels.</summary>
public sealed class AgentWorkbenchPanelTests : BunitContext
{
    private static readonly DateTimeOffset Date = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly Guid Revision = new("4db7e852-9901-4f30-939b-c9126a21b44e");
    private static readonly AgentWorkbenchSnapshot Empty = new(false,
        new("run", "Fixture run", ["Commander"], AgentMode.Tune, "Revision 01", 1, 100, "Active",
            "Local", "Supervised (not enforced)", AgentPoolMode.OriginalOnly),
        [], [], [], [], [], [], []);

    /// <summary>Registers the clock used by the run header.</summary>
    public AgentWorkbenchPanelTests()
    {
        Services.AddSingleton<TimeProvider>(new ManualAgentTimeProvider { Zone = TimeZoneInfo.Utc });
    }

    /// <summary>Checks ordering and both run filters.</summary>
    [Fact]
    public void LibrarySortsAndFiltersRuns()
    {
        var library = Render<RunLibrary>(parameters => parameters.Add(p => p.Runs, new AgentRunSummary[]
        {
            new("old", "Old Tune", ["Commander A"], AgentMode.Tune, "Revision 01", "Active", Date),
            new("analysis", "New Analyze", ["Commander B"], AgentMode.Analyze, "Revision 02", "Active", Date.AddDays(2)),
            new("finished", "Finished Tune", ["Commander C"], AgentMode.Tune, "Revision 03", "Finished", Date.AddDays(1))
        }));

        Assert.Equal(new[] { "New Analyze", "Finished Tune", "Old Tune" },
            library.FindAll("li a").Select(a => a.TextContent));
        Assert.Contains("Commander B", library.Find("li").TextContent);
        Assert.Contains("Revision 02", library.Find("li").TextContent);
        Assert.Equal(Date.AddDays(2).ToString("O"), library.Find("time").GetAttribute("datetime"));
        library.FindAll("select")[0].Change("Tune");
        Assert.Equal(2, library.FindAll("li").Count);
        library.FindAll("select")[1].Change("Finished");
        Assert.Equal("Finished Tune", library.Find("li a").TextContent);
    }

    /// <summary>Checks that empty results offer run setup.</summary>
    [Fact]
    public void EmptyLibraryOffersNewRun()
    {
        var opened = false;
        var library = Render<RunLibrary>(parameters => parameters.Add(p => p.OnNewRun, () => { opened = true; }));

        Assert.Contains("No runs found.", library.Markup);
        library.Find("button").Click();
        Assert.True(opened);
    }

    /// <summary>Checks that pool authority is deliberate and Trim has a sealed pool.</summary>
    [Fact]
    public void Continue_AllLegalAndTrimModes_RequiresApprovalAndLocksTrimPool()
    {
        var wizard = RenderWizard(_ => { }, successful: true);
        wizard.Find("input[type=url]").Input("https://archidekt.com/decks/123");
        Button(wizard, "Draft deck").Click();
        Button(wizard, "Continue").Click();
        wizard.FindAll("select")[1].Change("AllLegal");

        Assert.True(Button(wizard, "Continue").HasAttribute("disabled"));
        wizard.Find("input[type=checkbox]").Change(true);
        Assert.False(Button(wizard, "Continue").HasAttribute("disabled"));

        wizard.FindAll("select")[0].Change("Trim");
        Assert.Equal("Original cards only", wizard.FindAll("select")[1].QuerySelector("option")!.TextContent);
        Assert.Single(wizard.FindAll("select")[1].QuerySelectorAll("option"));
        Assert.Empty(wizard.FindAll("input[type=checkbox]"));
    }

    /// <summary>Checks that path-shaped pasted input is sent as decklist text.</summary>
    [Fact]
    public void DraftDeck_PathShapedPastedInput_SendsDecklistText()
    {
        AgentDraftRunSpecRequest? captured = null;
        var wizard = RenderWizard(request => captured = request);
        Assert.True(Button(wizard, "Continue").HasAttribute("disabled"));

        const string source = @"C:\decks\sample.txt";
        wizard.Find("select").Change("DecklistText");
        wizard.Find("textarea").Input(source);
        Button(wizard, "Draft deck").Click();

        Assert.NotNull(captured);
        Assert.Equal(AgentDraftDeckSourceKind.DecklistText, captured.SourceKind);
        Assert.Equal(source, captured.Source);
    }

    /// <summary>Checks that the reviewed Trim request keeps the original pool and omits Analyze settings.</summary>
    [Fact]
    public void InitializeRun_ReviewedTrim_UsesOriginalPoolAndOmitsLineageSettings()
    {
        JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true).SetVoidResult();
        var draft = new AgentRunDraftState();
        AgentInitializeRunRequest? initialized = null;
        var commanderId = Guid.Parse("b3694291-47f0-4644-8d9c-24587506ad3a");
        var wizard = Render<RunSetupWizard>(parameters => parameters
            .Add(p => p.Draft, draft)
            .Add(p => p.CanDraft, true)
            .Add(p => p.CanInitialize, true)
            .Add(p => p.OnDraft, (AgentDraftRunSpecRequest _) =>
            {
                draft.Import = AgentWorkbenchResult<AgentRunSpecDraft>.Succeeded(Guid.Empty, new()
                {
                    Spec = new()
                    {
                        SchemaVersion = 1,
                        Mode = AgentMode.Analyze,
                        Commanders = [new() { CardId = commanderId, Slot = 1 }],
                        InitialDeck = [new() { CardId = commanderId, Zone = AgentZone.CommandZone, Quantity = 1 }],
                        KnowledgeSource = AgentProvider.Local,
                        CanonicalCards = new Dictionary<Guid, AgentWorkbenchCardIdentity>
                        {
                            [commanderId] = new() { Name = "Commander" }
                        },
                        ToolSettings = new() { Parameters = new Dictionary<string, string> { ["analyze.maxLineageDepth"] = "4" } }
                    }
                }, "Draft ready.");
            })
            .Add(p => p.OnInitialize, (AgentInitializeRunRequest? request) => { initialized = request; }));

        wizard.Find("input[type=url]").Input("https://archidekt.com/decks/123");
        Button(wizard, "Draft deck").Click();
        Assert.Contains("Imported cards: 1", wizard.Markup);

        Button(wizard, "Continue").Click();
        wizard.FindAll("select")[0].Change("Trim");
        Button(wizard, "Continue").Click();
        Button(wizard, "Continue").Click();
        Assert.DoesNotContain("Maximum lineage depth", wizard.Markup);
        Button(wizard, "Initialize run").Click();

        Assert.NotNull(initialized);
        Assert.Equal(AgentMode.Trim, initialized.Spec.Mode);
        Assert.Equal(AgentPoolMode.OriginalOnly, initialized.Spec.PoolMode);
        Assert.Empty(initialized.Spec.ToolSettings.Parameters);
        Assert.False(initialized.Spec.ApproveAllLegal);
    }

    /// <summary>Checks that run metadata and preview labels render.</summary>
    [Fact]
    public void HeaderShowsKnowledgeAutonomyAndPreview()
    {
        var header = Render<RunHeader>(p => p.Add(x => x.Snapshot, Empty with { IsPreview = true }));

        Assert.Contains("Local", header.Markup);
        Assert.Contains("not enforced", header.Markup);
        Assert.Contains("Preview data", header.Markup);
        var connected = Render<RunHeader>(p => p.Add(x => x.Snapshot, Empty));
        Assert.Empty(connected.FindAll(".preview-banner"));
    }

    /// <summary>Checks which run metadata is visible with Run details closed.</summary>
    [Fact]
    public void HeaderKeepsRunLineOutsideClosedDetails()
    {
        var snapshot = Empty with
        {
            SelectedFinalRevisionId = Revision,
            StoppingReason = AgentEvaluationStoppingReason.Exhausted
        };
        var header = Render<RunHeader>(p => p.Add(x => x.Snapshot, snapshot));

        Assert.Equal("Fixture run", header.Find(".run-line h1").TextContent);
        Assert.Equal(new[] { "Mode", "Revision", "Cards", "Run state", "Autonomy", "Stopping reason" },
            header.FindAll(".run-meta dt").Select(term => term.TextContent));
        Assert.Equal("1 / 100 cards", header.FindAll(".run-meta dd")[2].TextContent.Trim());
        Assert.Equal("Active", header.Find(".run-line .run-state-pill").TextContent);
        Assert.Equal(AgentDisplayText.Format(AgentEvaluationStoppingReason.Exhausted),
            header.FindAll(".run-meta dd")[5].TextContent);
        Assert.Empty(header.FindAll(".run-meta details"));
        Assert.False(header.Find("header details").HasAttribute("open"));
        Assert.Equal("Run details", header.Find("header summary").TextContent);
        Assert.Equal(new[] { "Commanders", "Knowledge", "Candidate pool", "Final revision" },
            header.FindAll("header details dt").Select(term => term.TextContent));
    }

    /// <summary>Health chips expose their status for styling.</summary>
    [Fact]
    public void RunHealthChipsRenderClassesForUnknownPassingAndFailing()
    {
        var snapshot = Empty with
        {
            Budget = [new("Observations", 1, 100, 99, false)],
            Gates =
            [
                new("Deck size", AgentDisplayStatus.Fail, null, null, AgentGoalUnit.None),
                new("Early mana", AgentDisplayStatus.Unknown, null, null, AgentGoalUnit.None)
            ]
        };

        var health = Render<RunHealthSummary>(p => p.Add(x => x.Snapshot, snapshot));

        Assert.Contains("Early mana Unknown", health.Find(".health-pill.health-pill-unknown").TextContent);
        Assert.Equal("Budget ok", health.Find(".health-pill.health-pill-ok").TextContent);
        Assert.Contains("Deck size Fail", health.Find(".health-pill.health-pill-failing").TextContent);
    }

    /// <summary>Checks that a duration-only budget below its limit is reported as healthy.</summary>
    [Fact]
    public void RunHealthSummary_DurationOnlyBudgetBelowThreshold_ShowsBudgetOk()
    {
        var snapshot = Empty with
        {
            DurationLimit = TimeSpan.FromMinutes(30),
            DurationUsed = TimeSpan.FromMinutes(2)
        };
        var health = Render<RunHealthSummary>(p => p.Add(x => x.Snapshot, snapshot));
        var summary = health.Find("summary");

        Assert.Contains("Budget ok", summary.TextContent);
        Assert.DoesNotContain("Budget not available", summary.TextContent);
    }

    /// <summary>Checks duration formatting and the exhaustion threshold.</summary>
    [Theory]
    [InlineData(14_400_000_000L, "Duration 0:24:00 / 0:30:00")]
    [InlineData(18_000_000_000L, "Duration 0:30:00 / 0:30:00 · Exhausted")]
    [InlineData(44_397_179_359L, "Duration 1:13:59 / 0:30:00 · Exhausted")]
    public void RunHealthSummary_DurationNearLimit_ShowsFormattedDuration(long usedTicks, string expected)
    {
        var snapshot = Empty with
        {
            DurationLimit = TimeSpan.FromMinutes(30),
            DurationUsed = TimeSpan.FromTicks(usedTicks)
        };
        var health = Render<RunHealthSummary>(p => p.Add(x => x.Snapshot, snapshot));

        Assert.Equal(expected, health.Find("summary .health-pill").TextContent);
    }

    /// <summary>Checks which check statuses and budget values appear in the collapsed summary.</summary>
    [Theory]
    [InlineData(79, true)]
    [InlineData(80, true)]
    [InlineData(79, false)]
    public void RunHealthShowsAttentionAndBudgetThreshold(int used, bool hasAttention)
    {
        var snapshot = Empty with
        {
            Gates =
            [
                new("Passing constraint", AgentDisplayStatus.Pass, null, null, AgentGoalUnit.None),
                new("Deck size", hasAttention ? AgentDisplayStatus.Fail : AgentDisplayStatus.Pass, null, null, AgentGoalUnit.None)
            ],
            Goals =
            [
                new("Passing goal", AgentDisplayStatus.Pass, null, null, AgentGoalUnit.None),
                new("Early mana", hasAttention ? AgentDisplayStatus.Unknown : AgentDisplayStatus.Pass, null, null, AgentGoalUnit.None)
            ],
            Budget = [new("Observations", used, 100, 100 - used, false)]
        };
        var health = Render<RunHealthSummary>(p => p.Add(x => x.Snapshot, snapshot));

        Assert.False(health.Find("details").HasAttribute("open"));
        var summary = health.Find("summary").TextContent.Trim();
        Assert.StartsWith("Run health:", summary);
        Assert.DoesNotContain("Passing constraint", summary);
        Assert.DoesNotContain("Passing goal", summary);
        Assert.Contains(hasAttention ? "2 passing, hidden" : "4 passing, hidden", summary);
        Assert.Contains(used >= 80 ? "Observations 80 / 100" : "Budget ok", summary);
        if (hasAttention)
        {
            Assert.Contains("× Deck size Fail", summary);
            Assert.Contains("? Early mana Unknown", summary);
            Assert.DoesNotContain("all checks pass", summary);
        }
        else
        {
            Assert.Contains("all checks pass", summary);
            Assert.StartsWith("Run health: all checks pass ", summary);
            Assert.DoesNotContain("Deck size", summary);
            Assert.DoesNotContain("Early mana", summary);
        }
        Assert.Equal(new[] { "Constraints", "Goals", "Evidence", "Budget" },
            health.FindAll("details h3").Select(heading => heading.TextContent));
    }

    /// <summary>Checks that Analyze never presents the selected revision as final.</summary>
    [Fact]
    public void AnalyzeHeaderOmitsFinalRevision()
    {
        var snapshot = Empty with { Run = Empty.Run with { Mode = AgentMode.Analyze }, SelectedFinalRevisionId = Revision };
        var header = Render<RunHeader>(p => p.Add(x => x.Snapshot, snapshot));

        Assert.DoesNotContain("Final", header.Markup);
    }

    /// <summary>Checks card counts, filtering, marker text and escaping.</summary>
    [Fact]
    public void DeckShowsProposalAdditionsAndRemovalsOnlyWhenSupplied()
    {
        var rows = new AgentDeckCardRow[]
        {
            new("Leaving card", 1, AgentZone.MainDeck, "Creature", "", false, false, false)
        };
        var deck = Render<DeckPanel>(p => p.Add(x => x.Cards, rows)
            .Add(x => x.ProposalAdds, [new("Incoming card", 1, AgentZone.MainDeck)])
            .Add(x => x.ProposalRemoves, [new("Leaving card", 1, AgentZone.MainDeck)]));

        Assert.Contains("→ OUT", deck.Find(".deck-card-row").TextContent);
        Assert.Contains("Proposed additions", deck.Markup);
        Assert.Contains("← IN 1 × Incoming card", deck.Find("section[aria-label='Proposed additions'] li").TextContent.Trim());

        var current = Render<DeckPanel>(p => p.Add(x => x.Cards, rows));
        Assert.Empty(current.FindAll(".proposal-marker, section[aria-label='Proposed additions']"));
    }

    [Fact]
    public void RunHealthNamesAllNearLimitsAndIgnoresZeroLimits()
    {
        var snapshot = Empty with
        {
            Budget = [new("Observations", 80, 100, 20, false), new("Proposals", 9, 10, 1, false),
                new("Unconfigured", 0, 0, 0, false)]
        };
        var health = Render<RunHealthSummary>(p => p.Add(x => x.Snapshot, snapshot));

        Assert.Contains("Observations 80 / 100", health.Find("summary").TextContent);
        Assert.Contains("Proposals 9 / 10", health.Find("summary").TextContent);
        Assert.DoesNotContain("Unconfigured", health.Find("summary").TextContent);
    }

    [Fact]
    public void DeckPanel_FilterWithMarkupInCardName_RendersTextAndFiltersCards()
    {
        var rows = new AgentDeckCardRow[]
        {
            new("<strong>Finder</strong>", 2, AgentZone.MainDeck, "Creature", "", true, true, false),
            new("Other", 1, AgentZone.MainDeck, "Land", "", false, false, false)
        };
        var deck = Render<DeckPanel>(p => p.Add(x => x.Cards, rows)
            .Add(x => x.CardDetailState, AgentCardDetailState.Available));

        Assert.Contains("3 of 3 cards", deck.Markup);
        Assert.Contains("Creature (2)", deck.Markup);
        Assert.Contains("Protected", deck.Find(".deck-card-row").TextContent);
        Assert.Contains("Required package", deck.Find(".deck-card-row").TextContent);
        Assert.Contains("<strong>Finder</strong>", deck.Find(".deck-card-button").TextContent);
        Assert.Empty(deck.FindAll("strong"));
        deck.Find("input[type=search]").Input("finder");
        Assert.Contains("2 of 3 cards", deck.Markup);
        Assert.Single(deck.FindAll("li"));
        deck.Find(".deck-card-button").Click();
        Assert.Contains("Not available", deck.Find("dl").TextContent);
    }

    /// <summary>Checks the inspector text for known and unknown card constraints.</summary>
    /// <param name="flag">The protection and package membership values.</param>
    /// <param name="protection">The expected protection text.</param>
    /// <param name="package">The expected package membership text.</param>
    [Theory]
    [InlineData(true, "Protected", "Required package")]
    [InlineData(false, "Not protected", "Not in a required package")]
    [InlineData(null, "Not available", "Not available")]
    public void InspectorDistinguishesCardConstraintStates(bool? flag, string protection, string package)
    {
        var card = new AgentDeckCardRow("Example", 1, AgentZone.MainDeck, "", "", flag, flag, false);
        var inspector = Render<CardInspector>(p => p.Add(x => x.Card, card));

        var labels = inspector.FindAll("dt");
        Assert.Equal(protection, Assert.Single(labels, label => label.TextContent == "Protection")
            .NextElementSibling!.TextContent.Trim());
        Assert.Equal(package, Assert.Single(labels, label => label.TextContent == "Package membership")
            .NextElementSibling!.TextContent.Trim());
    }

    /// <summary>Checks empty deck and inspector messages.</summary>
    [Fact]
    public void EmptyDeckAndInspectorExplainWhatIsMissing()
    {
        Assert.Contains("No cards to display", Render<DeckPanel>().Markup);
        Assert.Contains("Select a card", Render<CardInspector>().Markup);
    }

    [Fact]
    public void FromSnapshot_UnmetGoalsWithSameReason_ExportsDistinctNamedLines()
    {
        const string reason = "No stored evaluation covers this goal.";
        var snapshot = Empty with
        {
            UnmetGoals =
            [
                new() { Kind = AgentGoalKind.Bracket, Reason = reason },
                new() { Kind = AgentGoalKind.DeckCount, Reason = reason }
            ]
        };

        var export = AgentRevisionExport.FromSnapshot(snapshot);

        Assert.NotNull(export);
        Assert.Equal(new[] { $"Bracket · {reason}", $"Deck count · {reason}" }, export.UnmetGoals);
    }

    /// <summary>Checks unchecked and inherited gates and direct values.</summary>
    [Fact]
    public void EvaluationReportsUnknownAndInherited()
    {
        Assert.Contains("Goal measurements not available", Render<GoalEvaluationPanel>(p => p.Add(x => x.Snapshot, Empty)).Markup);
        var snapshot = Empty with
        {
            Gates =
            [
                new("Bracket", AgentDisplayStatus.Unknown, null, "3", AgentGoalUnit.None),
                new("Deck size", AgentDisplayStatus.Inherited, "102", "101", AgentGoalUnit.Count)
            ],
            Goals = [new("Castability", AgentDisplayStatus.Unknown, "65", "71", AgentGoalUnit.PercentagePoints)]
        };
        var evaluation = Render<GoalEvaluationPanel>(p => p.Add(x => x.Snapshot, snapshot));

        Assert.Contains("Unknown", evaluation.Find(".evaluation-list .gate-status").TextContent);
        Assert.DoesNotContain("Pass", evaluation.Markup);
        Assert.Contains("Inherited", evaluation.Markup);
        Assert.Equal("65", evaluation.Find(".evaluation-list[aria-labelledby='workbench-evaluation-goals'] .evaluation-before").TextContent);
        var goalValues = evaluation.Find(".evaluation-list[aria-labelledby='workbench-evaluation-goals'] .evaluation-values");
        Assert.EndsWith("After 71 percentage points", goalValues.TextContent.Trim());
        Assert.EndsWith("After 3", evaluation.Find(".evaluation-list .evaluation-values").TextContent.Trim());
    }

    /// <summary>Checks counter rows and native progress at each permitted usage level.</summary>
    [Theory]
    [InlineData(3, 30, 27, false, "3 / 30 used · 27 remaining")]
    [InlineData(79, 100, 21, false, "79 / 100 used · 21 remaining")]
    [InlineData(80, 100, 20, false, "80 / 100 used · 20 remaining · Low")]
    [InlineData(10, 10, 0, true, "10 / 10 used · 0 remaining · Exhausted")]
    public void BudgetIndicator_PermittedCounter_ShowsUsageAndProgress(
        int used, int limit, int remaining, bool exhausted, string expected)
    {
        var snapshot = Empty with { Budget = [new("Proposals", used, limit, remaining, exhausted)] };
        var budget = Render<BudgetIndicator>(parameters => parameters.Add(x => x.Snapshot, snapshot));

        Assert.Equal(expected, budget.Find(".budget-values").TextContent);
        var progress = budget.Find("progress[aria-label='Proposals']");
        Assert.Equal(used.ToString(), progress.GetAttribute("value"));
        Assert.Equal(limit.ToString(), progress.GetAttribute("max"));
    }

    /// <summary>Checks that a disabled counter has no usage numbers, progress, or health pill.</summary>
    [Fact]
    public void BudgetIndicator_ZeroLimit_ShowsNotAllowedWithoutUsageOrPill()
    {
        var snapshot = Empty with { Budget = [new("Proposals", 0, 0, 0, true)] };
        var budget = Render<BudgetIndicator>(parameters => parameters.Add(x => x.Snapshot, snapshot));
        var health = Render<RunHealthSummary>(parameters => parameters.Add(x => x.Snapshot, snapshot));

        Assert.Equal("Proposals", budget.Find(".budget-label").TextContent);
        Assert.Equal("Not allowed in this run", budget.Find(".budget-values").TextContent);
        Assert.Empty(budget.FindAll("progress"));
        Assert.Empty(health.FindAll(".health-pill"));
    }

    /// <summary>Checks the empty counter and duration messages.</summary>
    [Fact]
    public void BudgetIndicator_MissingBudget_ShowsUnavailableMessages()
    {
        var budget = Render<BudgetIndicator>(parameters => parameters.Add(x => x.Snapshot, Empty));

        Assert.Contains("Budget counters not available.", budget.Markup);
        Assert.Contains("Duration not available.", budget.Markup);
        Assert.Empty(budget.FindAll("progress"));
    }

    [Fact]
    public void GoalEvaluationPanel_PassingGateWithoutMeasurements_OmitsBeforeAndAfterLine()
    {
        var snapshot = Empty with
        {
            Gates = [new("Game Changer cap", AgentDisplayStatus.Pass, null, null, AgentGoalUnit.None)]
        };
        var panel = Render<GoalEvaluationPanel>(p => p.Add(x => x.Snapshot, snapshot));

        var gate = panel.Find(".evaluation-list[aria-labelledby='workbench-evaluation-gates'] .evaluation-row");
        Assert.Contains("Game Changer cap", gate.TextContent);
        Assert.Empty(gate.QuerySelectorAll(".evaluation-values"));
    }

    [Theory]
    [InlineData(AgentWorkbenchRunState.Active, "0:10:00 / 4:00:00 used · 3:50:00 remaining")]
    [InlineData(AgentWorkbenchRunState.Finalized, "0:00:02 / 4:00:00 used · 3:59:58 remaining")]
    public void BudgetIndicator_RunWithDeadline_UsesElapsedTimeOnlyWhileActive(
        AgentWorkbenchRunState state, string expected)
    {
        var clock = Assert.IsType<ManualAgentTimeProvider>(Services.GetRequiredService<TimeProvider>());
        var startedAt = clock.GetUtcNow();
        var limit = TimeSpan.FromHours(4);
        var reported = TimeSpan.FromSeconds(2);
        clock.Advance(TimeSpan.FromMinutes(10));
        var snapshot = Empty with
        {
            Run = Empty.Run with { RunState = state, Deadline = startedAt + limit },
            DurationLimit = limit,
            DurationUsed = reported,
            DurationRemaining = limit - reported
        };

        var budget = Render<BudgetIndicator>(p => p.Add(x => x.Snapshot, snapshot));

        Assert.Equal(expected, budget.Find(".budget-values").TextContent.Trim());
    }

    [Theory]
    [InlineData(-1, "0:00:00 / 4:00:00 used · 4:00:00 remaining", null)]
    [InlineData(210, "3:30:00 / 4:00:00 used · 0:30:00 remaining · Low", "Duration 3:30:00 / 4:00:00")]
    [InlineData(241, "4:00:00 / 4:00:00 used · 0:00:00 remaining · Exhausted", "Duration 4:00:00 / 4:00:00 · Exhausted")]
    public void RunHealthSummary_LiveDurationClampsAndDrivesSeverity(int elapsedMinutes, string row, string? pill)
    {
        var startedAt = DateTimeOffset.UnixEpoch;
        var limit = TimeSpan.FromHours(4);
        var reported = TimeSpan.FromSeconds(30);
        var snapshot = Empty with
        {
            Run = Empty.Run with { RunState = AgentWorkbenchRunState.Active, Deadline = startedAt + limit },
            DurationLimit = limit,
            DurationUsed = reported,
            DurationRemaining = limit - reported
        };

        var panel = Render<RunHealthSummary>(p => p.Add(x => x.Snapshot, snapshot)
            .Add(x => x.Now, startedAt.AddMinutes(elapsedMinutes)));

        Assert.Equal(row, panel.FindAll(".budget-values").Last().TextContent.Trim());
        var durationPill = panel.FindAll(".health-pill").SingleOrDefault(x => x.TextContent.StartsWith("Duration "));
        Assert.Equal(pill, durationPill?.TextContent);
    }

    /// <summary>Checks the duration row at normal, low, and exhausted usage.</summary>
    [Theory]
    [InlineData(3, "0:03:00 / 0:30:00 used · 0:27:00 remaining")]
    [InlineData(24, "0:24:00 / 0:30:00 used · 0:06:00 remaining · Low")]
    [InlineData(30, "0:30:00 / 0:30:00 used · 0:00:00 remaining · Exhausted")]
    public void BudgetIndicator_ReportedDuration_ShowsUsageAndStatus(int minutesUsed, string expected)
    {
        var snapshot = Empty with
        {
            DurationLimit = TimeSpan.FromMinutes(30),
            DurationUsed = TimeSpan.FromMinutes(minutesUsed),
            DurationRemaining = TimeSpan.FromMinutes(30 - minutesUsed)
        };
        var budget = Render<BudgetIndicator>(parameters => parameters.Add(x => x.Snapshot, snapshot));

        Assert.Equal(expected, budget.Find(".budget-values").TextContent);
    }

    /// <summary>Checks whole-second formatting for all three budget durations.</summary>
    [Fact]
    public void BudgetIndicator_DurationBudget_FormatsUsedLimitAndRemaining()
    {
        var snapshot = Empty with
        {
            DurationLimit = TimeSpan.FromMinutes(30),
            DurationUsed = TimeSpan.FromSeconds(1440.5),
            DurationRemaining = TimeSpan.FromSeconds(359.5)
        };
        var budget = Render<BudgetIndicator>(p => p.Add(x => x.Snapshot, snapshot));

        Assert.Equal("0:24:00 / 0:30:00 used · 0:05:59 remaining · Low", budget.Find(".budget-values").TextContent.Trim());
    }

    /// <summary>Checks per-item provenance and distinguishes verified empty results from missing evidence.</summary>
    [Fact]
    public void EvidenceDistinguishesVerifiedEmptyFromUnavailable()
    {
        Assert.Contains("Evidence not available", Render<EvidenceExplorer>(p => p.Add(x => x.Snapshot, Empty)).Markup);
        var snapshot = Empty with
        {
            Evidence =
            [
                new("Roles", AgentProvider.Scryfall, Revision, AgentEvidenceStatus.NoData, AgentEvidenceFreshness.Fresh,
                    AgentEvidenceCompleteness.Complete, true, Date, false) { ObservedRevisionLabel = "Revision 02" },
                new("Mana", AgentProvider.Local, Revision, AgentEvidenceStatus.Partial, AgentEvidenceFreshness.Stale,
                    AgentEvidenceCompleteness.Partial, false, Date, true)
            ],
            EvidenceFailure = "Provider timed out."
        };
        var evidence = Render<EvidenceExplorer>(p => p.Add(x => x.Snapshot, snapshot));
        var items = evidence.FindAll(".evidence-list li");

        Assert.Contains("Scryfall", items[0].TextContent);
        Assert.Contains("Revision 02", items[0].TextContent);
        Assert.DoesNotContain(Revision.ToString(), items[0].TextContent);
        Assert.Contains("Revision not available", items[1].TextContent);
        Assert.Contains("Verified result: no data", items[0].TextContent);
        Assert.Contains("Cached", items[0].TextContent);
        Assert.Contains("Partial coverage", items[1].TextContent);
        Assert.Contains("Provider timed out.", evidence.Markup);
    }

    private IRenderedComponent<RunSetupWizard> RenderWizard(Action<AgentDraftRunSpecRequest> inspect, bool successful = false)
    {
        JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true).SetVoidResult();
        var draft = new AgentRunDraftState();
        return Render<RunSetupWizard>(parameters => parameters
            .Add(p => p.Draft, draft)
            .Add(p => p.CanDraft, true)
            .Add(p => p.CanInitialize, true)
            .Add(p => p.OnDraft, (AgentDraftRunSpecRequest request) =>
            {
                inspect(request);
                draft.Import = successful
                    ? AgentRunSetupWizardTests.SuccessfulDraft()
                    : AgentWorkbenchResult<AgentRunSpecDraft>.NotConnected(Guid.Empty, "Not connected.");
            }));
    }

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<RunSetupWizard> wizard, string label) =>
        wizard.FindAll("button").Single(button => button.TextContent.Trim() == label);
}
