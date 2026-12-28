using Bunit;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Shared.Agent;

namespace DeckFlow.Studio.Tests;

/// <summary>Checks how the Workbench displays absent measurements and checks.</summary>
public sealed class AgentNothingToJudgeTests : BunitContext
{
    private static readonly AgentWorkbenchSnapshot Empty = new(false,
        new("run", "Fixture run", ["Commander"], AgentMode.Tune, "Revision 01", 1, 100, "Active",
            "Local", "Supervised (not enforced)", AgentPoolMode.OriginalOnly),
        [], [], [], [], [], [], []);

    /// <summary>Checks that a known empty goal list without measurements does not suggest success.</summary>
    [Fact]
    public void GoalEvaluationPanel_NoMeasurementsAndKnownEmptyUnmetGoals_ShowsNothingToJudge()
    {
        var snapshot = Empty with
        {
            UnmetGoals = []
        };
        var panel = Render<GoalEvaluationPanel>(p => p.Add(x => x.Snapshot, snapshot));

        Assert.Equal("There are no goal measurements to judge.",
            panel.Find("#workbench-evaluation-goals + p").TextContent);
        Assert.DoesNotContain("No unmet goals.", panel.Markup);
        Assert.DoesNotContain("Goal measurements not available.", panel.Markup);
    }

    /// <summary>Checks that unknown unmet goals remain distinct from a known empty list.</summary>
    [Fact]
    public void GoalEvaluationPanel_NoMeasurementsAndUnknownUnmetGoals_ShowsUnavailableMessages()
    {
        var panel = Render<GoalEvaluationPanel>(p => p.Add(x => x.Snapshot, Empty));

        Assert.Contains("Unmet goals not available.", panel.Markup);
        Assert.Equal("Goal measurements not available.",
            panel.Find("#workbench-evaluation-goals + p").TextContent);
        Assert.DoesNotContain("No unmet goals.", panel.Markup);
    }

    /// <summary>Checks that reported unmet goals remain visible without measurements.</summary>
    [Fact]
    public void GoalEvaluationPanel_NoMeasurementsAndReportedUnmetGoal_ShowsReasonAndUnavailableMeasurements()
    {
        var snapshot = Empty with
        {
            UnmetGoals =
            [
                new AgentUnmetRequirement
                {
                    Kind = AgentGoalKind.Castability,
                    Reason = "Early mana is below target."
                }
            ]
        };
        var panel = Render<GoalEvaluationPanel>(p => p.Add(x => x.Snapshot, snapshot));

        Assert.Contains("Early mana is below target.", panel.Markup);
        Assert.Equal("Goal measurements not available.",
            panel.Find("#workbench-evaluation-goals + p").TextContent);
        Assert.DoesNotContain("No unmet goals.", panel.Markup);
    }

    /// <summary>Checks the success message when measurements are available and no goals are unmet.</summary>
    [Fact]
    public void GoalEvaluationPanel_MeasurementAndKnownEmptyUnmetGoals_ShowsNoUnmetGoals()
    {
        var snapshot = Empty with
        {
            Goals = [new("Castability", AgentDisplayStatus.Pass, "65", "71", AgentGoalUnit.PercentagePoints)],
            UnmetGoals = []
        };
        var panel = Render<GoalEvaluationPanel>(p => p.Add(x => x.Snapshot, snapshot));

        Assert.Contains("No unmet goals.", panel.Markup);
        Assert.Contains("Castability", panel.Find("[aria-labelledby='workbench-evaluation-goals']").TextContent);
        Assert.DoesNotContain("There are no goal measurements to judge.", panel.Markup);
    }

    /// <summary>Checks that only proposals with gates show a passing count.</summary>
    /// <param name="hasGates">Whether the proposal includes gate results.</param>
    /// <param name="expected">The expected disclosure label.</param>
    [Theory]
    [InlineData(false, "Gates and required packages (nothing to check)")]
    [InlineData(true, "Gates and required packages (1 of 2 passed)")]
    public void ProposalCard_GateAvailability_ShowsNothingToCheckOrPassingCount(bool hasGates, string expected)
    {
        var proposal = new AgentWorkbenchProposal("preview", "base", "candidate", [], [],
            false, false, AgentDisplayStatus.Unknown, "")
        {
            Gates = hasGates
                ? [
                    new("Deck size", AgentDisplayStatus.Pass, null, null, AgentGoalUnit.Count),
                    new("Bracket", AgentDisplayStatus.Unknown, null, null, AgentGoalUnit.None)
                ]
                : []
        };
        using var panel = Render<ProposalCard>(p => p.Add(x => x.Proposal, proposal));

        var heading = Assert.Single(panel.FindAll(".proposal-measured h5"),
            item => item.TextContent.StartsWith("Gates and required packages", StringComparison.Ordinal));
        Assert.Equal(expected, heading.TextContent.Trim());
    }

    /// <summary>Checks the text and styling when neither evaluation nor budget data is available.</summary>
    [Fact]
    public void RunHealthSummary_NoChecksOrBudget_ShowsUnavailableStates()
    {
        var health = Render<RunHealthSummary>(p => p.Add(x => x.Snapshot, Empty));
        var summary = health.Find(".run-health > summary");

        Assert.Contains("no check results available", summary.TextContent);
        Assert.Contains("Budget not available", summary.TextContent);
        Assert.DoesNotContain("all checks pass", summary.TextContent);
        Assert.DoesNotContain("Budget ok", summary.TextContent);
        Assert.Empty(summary.QuerySelectorAll(".health-pill-ok"));
    }
}
