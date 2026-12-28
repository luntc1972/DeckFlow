using System.Globalization;
using DeckFlow.Core.Agent;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Checks the measured and qualitative projections of stored proposals.</summary>
public sealed class AgentProposalViewMapperTests
{
    private static readonly string PreviewId = new('1', 64);

    /// <summary>Displays all applicable criteria in their sealed order.</summary>
    [Theory]
    [InlineData(AgentGoalDirection.Increase, "3", null, null, null, "at least 3; higher is better", AgentGoalKind.DeckCount)]
    [InlineData(AgentGoalDirection.Decrease, null, "7", null, null, "at most 7; lower is better", AgentGoalKind.DeckCount)]
    [InlineData(AgentGoalDirection.Increase, "3", "7", null, null, "3 to 7; higher is better", AgentGoalKind.DeckCount)]
    [InlineData(AgentGoalDirection.Increase, null, null, null, null, "higher is better", AgentGoalKind.DeckCount)]
    [InlineData(AgentGoalDirection.Increase, null, null, "2", null, "increase by at least 2", AgentGoalKind.DeckCount)]
    [InlineData(AgentGoalDirection.Decrease, null, null, null, null, "lower is better", AgentGoalKind.DeckCount)]
    [InlineData(AgentGoalDirection.Decrease, null, null, "2", null, "decrease by at least 2", AgentGoalKind.DeckCount)]
    [InlineData(AgentGoalDirection.Increase, "3", "7", "2", "1", "3 to 7; increase by at least 2; a drop of up to 1 is tolerated", AgentGoalKind.DeckCount)]
    [InlineData(AgentGoalDirection.Increase, "3.00001", "7.001", "2.001", "1.001", "3.00001 to 7.001; increase by at least 2.001; a drop of up to 1.001 is tolerated", AgentGoalKind.DeckCount)]
    [InlineData(AgentGoalDirection.Decrease, null, null, "2", "1", "decrease by at least 2; a rise of up to 1 is tolerated", AgentGoalKind.DeckCount)]
    [InlineData(AgentGoalDirection.Maintain, null, null, null, null, "keep", AgentGoalKind.DeckCount)]
    [InlineData(AgentGoalDirection.Maintain, null, null, null, "1", "keep; a change of up to 1 is tolerated", AgentGoalKind.DeckCount)]
    [InlineData(AgentGoalDirection.Maintain, null, null, "2", null, "keep", AgentGoalKind.DeckCount)]
    [InlineData(AgentGoalDirection.Maintain, null, null, null, null, "no fixed target", AgentGoalKind.RequiredPackage)]
    public void Map_SealedCriteria_AreAllInTheTarget(AgentGoalDirection direction, string? floor,
        string? ceiling, string? minimum, string? tolerance, string expected, AgentGoalKind kind)
    {
        var goal = new AgentGoal
        {
            Kind = kind,
            Unit = kind == AgentGoalKind.RequiredPackage ? AgentGoalUnit.None : AgentGoalUnit.Count,
            Direction = direction,
            Floor = Parse(floor),
            Ceiling = Parse(ceiling),
            MinimumImprovement = Parse(minimum),
            RegressionTolerance = Parse(tolerance)
        };

        var proposal = Map(Stored([Evaluation(goal)]));

        Assert.Equal(expected, Assert.Single(proposal.Goals).Target);
    }

    /// <summary>Uses the stored deck counts and reason.</summary>
    [Fact]
    public void Map_DeckCountGoal_ShowsStoredBeforeAndAfter()
    {
        var goal = Measured(102, 100);

        var row = Assert.Single(Map(Stored([goal])).Goals);

        Assert.Equal("Deck count", row.Label);
        Assert.Equal("102", row.Before);
        Assert.Equal("100", row.After);
        Assert.Equal(AgentGoalUnit.Count, row.Unit);
        Assert.Equal(AgentDisplayStatus.Pass, row.Status);
        Assert.Equal(goal.Reason, row.Detail);
    }

    /// <summary>Displays a required package's result without inventing measurements.</summary>
    [Fact]
    public void Map_PackageGoal_ShowsReasonWithoutNumbers()
    {
        var goal = Evaluation(new AgentGoal { Kind = AgentGoalKind.RequiredPackage, Unit = AgentGoalUnit.None });

        var row = Assert.Single(Map(Stored([goal])).Goals);

        Assert.Equal("Required package", row.Label);
        Assert.Equal(AgentDisplayStatus.Assessed, row.Status);
        Assert.Equal(goal.Reason, row.Detail);
        Assert.Null(row.Before);
        Assert.Null(row.After);
    }

    /// <summary>Keeps strategic reasons and evidence in the judgment projection.</summary>
    [Fact]
    public void Map_StrategicGoal_IsInJudgmentOnly()
    {
        var strategic = Evaluation(new AgentGoal { Kind = AgentGoalKind.StrategicAssessment }) with
        {
            Reason = "The candidate sets up earlier.",
            EvidenceIds = [Guid.NewGuid(), Guid.NewGuid()]
        };
        var measured = Measured(102, 100) with { GoalIndex = 1, EvidenceIds = [Guid.NewGuid()] };

        var proposal = Map(Stored([strategic, measured]));

        Assert.Equal(measured.Reason, Assert.Single(proposal.Goals).Detail);
        Assert.Equal(measured.Reason, Assert.Single(proposal.MeasuredEvidence));
        Assert.Empty(proposal.Unknowns);
        Assert.Equal(Assert.Single(measured.EvidenceIds).ToString(), Assert.Single(proposal.EvidenceSources));
        Assert.Equal(strategic.Reason, Assert.Single(proposal.QualitativeJudgment));
        Assert.Equal(strategic.EvidenceIds.Select(id => id.ToString()), proposal.JudgmentEvidenceSources);
        Assert.Equal(1, proposal.GoalsMeasured);
    }

    /// <summary>Separates the unknown strategic label from its reason and the measured unknowns.</summary>
    [Fact]
    public void Map_UnknownStrategicAndUnknownMeasuredGoal_AreKeptApart()
    {
        var strategic = Evaluation(new AgentGoal { Kind = AgentGoalKind.StrategicAssessment }) with
        {
            Status = AgentGoalEvaluationStatus.Unknown,
            Reason = "The plan's resilience is uncertain."
        };
        var measured = Evaluation(new AgentGoal { Kind = AgentGoalKind.Castability, Unit = AgentGoalUnit.PercentagePoints }) with
        {
            GoalIndex = 1,
            Status = AgentGoalEvaluationStatus.Unknown,
            Reason = "The castability measurement is missing."
        };
        var gate = new AgentEvaluationGate
        {
            GoalIndex = strategic.GoalIndex,
            Status = AgentEvaluationGateStatus.Unknown,
            Reason = $"Required goal evidence is unknown. {strategic.Reason}"
        };

        var proposal = Map(Stored([strategic, measured], [gate]));

        Assert.Equal(measured.Reason, Assert.Single(proposal.Goals).Detail);
        Assert.Equal(measured.Reason, Assert.Single(proposal.Unknowns));
        var unknown = Assert.Single(proposal.UnknownStrategicGoals);
        Assert.Equal("Strategic assessment", unknown.Label);
        Assert.Equal(AgentDisplayStatus.Unknown, unknown.Status);
        Assert.Null(unknown.Detail);
        Assert.Equal("Strategic assessment", Assert.Single(proposal.Gates).Label);
        Assert.Equal(strategic.Reason, Assert.Single(proposal.QualitativeJudgment));
        Assert.False(Map(Stored([strategic])).IsEligible);
    }

    /// <summary>Formats measurements and targets independently of the current culture.</summary>
    [Fact]
    public void Map_DecimalValue_UsesInvariantCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var row = Assert.Single(Map(Stored([Measured(2.5m, 3.5m, floor: 3.25m)])).Goals);

            Assert.Equal("2.5", row.Before);
            Assert.Equal("3.5", row.After);
            Assert.Equal("at least 3.25; higher is better", row.Target);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>Extends precision only as needed to preserve the sealed comparisons.</summary>
    [Theory]
    [InlineData("2.996", "3.0001", "3.00001", null, AgentGoalDirection.Increase, null, null, "3", "3.0001")]
    [InlineData("90.001", "90.73770491803278688524590164", "90", null, AgentGoalDirection.Increase, null, null, "90.001", "90.74")]
    [InlineData("2.996", "3.00", "3", null, AgentGoalDirection.Increase, null, null, "2.996", "3")]
    [InlineData("4", "2.996", "3", null, AgentGoalDirection.Increase, null, null, "4", "2.996")]
    [InlineData("2.996", "2.9955", "3", null, AgentGoalDirection.Increase, null, null, "2.996", "2.9955")]
    [InlineData("2.9955", "2.996", "3", null, AgentGoalDirection.Increase, null, null, "2.9955", "2.996")]
    [InlineData("2", "3.004", null, "3", AgentGoalDirection.Decrease, null, null, "2", "3.004")]
    [InlineData("4", "2.99996", "3", null, AgentGoalDirection.Increase, null, null, "4", "2.99996")]
    [InlineData("4", "2.9999999999999999999999999999", "3", null, AgentGoalDirection.Increase, null, null, "4", "2.9999999999999999999999999999")]
    [InlineData("2", "3.0000100", "3.00001", null, AgentGoalDirection.Increase, null, null, "2", "3.00001")]
    [InlineData("2.994", "3.993", null, null, AgentGoalDirection.Increase, "1", null, "2.994", "3.99")]
    [InlineData("4", "3.004", null, null, AgentGoalDirection.Decrease, "1", null, "4", "3.004")]
    [InlineData("4", "2.996", null, null, AgentGoalDirection.Increase, null, "1", "4", "2.996")]
    [InlineData("2", "3.004", null, null, AgentGoalDirection.Decrease, null, "1", "2", "3.004")]
    [InlineData("2", "3.004", null, null, AgentGoalDirection.Maintain, null, "1", "2", "3.004")]
    [InlineData("4", "2.996", null, null, AgentGoalDirection.Maintain, null, "1", "4", "2.996")]
    [InlineData("4", "3.004", null, null, AgentGoalDirection.Maintain, "1", null, "4", "3")]
    [InlineData("90.7377049", "90.7361", "80", null, AgentGoalDirection.Increase, null, null, "90.74", "90.736")]
    [InlineData("90.001", "90.004", null, null, AgentGoalDirection.Maintain, null, null, "90", "90.004")]
    [InlineData("90.7361", "90.7377049", null, null, AgentGoalDirection.Increase, null, null, "90.736", "90.74")]
    [InlineData("90.73770491803278688524590164", "90.73770491803278688524590164", null, null, AgentGoalDirection.Increase, null, null, "90.74", "90.74")]
    [InlineData("90.73770491803278688524590164", "90.73770491803278688524590164", null, null, AgentGoalDirection.Increase, null, "0", "90.74", "90.74")]
    [InlineData("2.996", "2.996", null, null, AgentGoalDirection.Decrease, "0.004", null, "3", "3")]
    [InlineData("2.996", "2.995", null, null, AgentGoalDirection.Increase, null, "0.004", "2.996", "2.995")]
    [InlineData("2.996", "2.995", null, null, AgentGoalDirection.Increase, "0.01", "0.01", "3", "2.995")]
    [InlineData("2.002", "2.998", null, null, AgentGoalDirection.Increase, "1", null, "2", "2.998")]
    [InlineData("2.004", "3.0041", null, null, AgentGoalDirection.Increase, "1", null, "2", "3.0041")]
    [InlineData("2.004", "3.014", null, null, AgentGoalDirection.Increase, "1.012", null, "2", "3.01")]
    [InlineData("90.7377049", "91.9833333", null, null, AgentGoalDirection.Increase, null, null, "90.74", "91.98")]
    [InlineData("79228162514264337593543950335", "-1", null, null, AgentGoalDirection.Decrease, "1", null, "79228162514264337593543950335", "-1")]
    public void Map_ValueWithMoreThanTwoDecimals_IsNotRounded(string before, string after, string? floor,
        string? ceiling, AgentGoalDirection direction, string? minimum, string? tolerance,
        string expectedBefore, string expectedAfter)
    {
        var measurement = Measured(decimal.Parse(before, CultureInfo.InvariantCulture),
            decimal.Parse(after, CultureInfo.InvariantCulture));
        var goal = measurement.Goal with
        {
            Kind = AgentGoalKind.Castability,
            Unit = AgentGoalUnit.PercentagePoints,
            Direction = direction,
            Floor = Parse(floor),
            Ceiling = Parse(ceiling),
            MinimumImprovement = Parse(minimum),
            RegressionTolerance = Parse(tolerance)
        };
        var evaluation = measurement with
        {
            Goal = goal,
            Measurement = measurement.Measurement! with { Goal = goal }
        };
        var row = Assert.Single(Map(Stored([evaluation])).Goals);

        Assert.Equal(expectedBefore, row.Before);
        Assert.Equal(expectedAfter, row.After);
    }

    /// <summary>Rounds comparison values without considering the goal's sealed thresholds.</summary>
    [Fact]
    public void MapGoal_Comparison_RoundsWithoutThresholds()
    {
        var goal = Measured(4m, 2.996m, floor: 3m);

        Assert.Equal("2.996", Assert.Single(Map(Stored([goal])).Goals).After);
        var comparison = AgentProposalViewMapper.MapGoal(goal, useThresholds: false);
        Assert.Equal("4", comparison.Before);
        Assert.Equal("3", comparison.After);
    }

    /// <summary>Leaves unitless values out of measured progress comparisons.</summary>
    [Theory]
    [InlineData("90.7377049", "90.7361", "90.74", "90.74")]
    [InlineData("-2.995", "3.005", "-3", "3.01")]
    public void Map_UnitNoneWithoutThresholds_RoundsWithoutFixedTarget(
        string before, string after, string expectedBefore, string expectedAfter)
    {
        var measurement = Measured(decimal.Parse(before, CultureInfo.InvariantCulture),
            decimal.Parse(after, CultureInfo.InvariantCulture));
        var goal = measurement.Goal with { Unit = AgentGoalUnit.None };
        var evaluation = measurement with
        {
            Goal = goal,
            Measurement = measurement.Measurement! with { Goal = goal }
        };

        var row = Assert.Single(Map(Stored([evaluation])).Goals);

        Assert.Equal("no fixed target", row.Target);
        Assert.Equal(expectedBefore, row.Before);
        Assert.Equal(expectedAfter, row.After);
    }

    /// <summary>Uses stored positions even when labels repeat and entries are missing.</summary>
    [Fact]
    public void Map_RepeatedLabels_HaveUniqueRowIds()
    {
        var goal = Measured(102, 100);
        var gate = new AgentEvaluationGate { Status = AgentEvaluationGateStatus.Passed, Reason = "Gate passed." };

        var proposal = Map(Stored([goal, null!, goal], [gate, null!, gate]));

        Assert.Equal(new string?[] { $"p-{PreviewId}-goal-0", $"p-{PreviewId}-goal-2" }, proposal.Goals.Select(row => row.RowId));
        Assert.Equal(new string?[] { $"p-{PreviewId}-gate-0", $"p-{PreviewId}-gate-2" }, proposal.Gates.Select(row => row.RowId));
        Assert.False(proposal.IsEligible);
        Assert.Null(AgentProposalViewMapper.MapGoal(goal).RowId);
        Assert.Null(AgentProposalViewMapper.MapGate(gate).RowId);
    }

    /// <summary>Uses the preview identity consistently across mappings.</summary>
    [Fact]
    public void Map_SameProposalTwice_KeepsRowIds()
    {
        var gate = new AgentEvaluationGate { Status = AgentEvaluationGateStatus.Passed, Reason = "Gate passed." };
        var stored = Stored([Measured(102, 100)], [gate]);
        var other = stored with { PreviewId = new string('2', 64) };

        var firstIds = RowIds(Map(stored));

        Assert.Equal(firstIds, RowIds(Map(stored)));
        Assert.Empty(firstIds.Intersect(RowIds(Map(other))));
    }

    private static string?[] RowIds(AgentWorkbenchProposal proposal) =>
        proposal.Goals.Concat(proposal.Gates).Select(row => row.RowId).ToArray();

    private static decimal? Parse(string? value) =>
        value is null ? null : decimal.Parse(value, CultureInfo.InvariantCulture);

    private static AgentGoalEvaluation Measured(decimal before, decimal after, decimal? floor = null)
    {
        var goal = new AgentGoal
        {
            Kind = floor is null ? AgentGoalKind.DeckCount : AgentGoalKind.Castability,
            Unit = floor is null ? AgentGoalUnit.Count : AgentGoalUnit.PercentagePoints,
            Direction = floor is null ? AgentGoalDirection.Decrease : AgentGoalDirection.Increase,
            Floor = floor
        };
        return Evaluation(goal) with
        {
            Status = AgentGoalEvaluationStatus.Improved,
            MeetsBounds = true,
            Measurement = new AgentMeasuredCriterion
            {
                Goal = goal,
                Before = before,
                After = after,
                Status = AgentEvidenceStatus.Available
            }
        };
    }

    private static AgentGoalEvaluation Evaluation(AgentGoal goal) => new()
    {
        GoalIndex = 0,
        Goal = goal,
        Reason = "The stored evaluation reason.",
        Status = AgentGoalEvaluationStatus.Assessed
    };

    private static AgentStoredProposal Stored(IReadOnlyList<AgentGoalEvaluation> goals,
        IReadOnlyList<AgentEvaluationGate>? gates = null)
    {
        var baseline = Revision();
        return new AgentStoredProposal
        {
            PreviewId = PreviewId,
            BlobHash = "stored hash",
            Status = AgentStoredProposalStatus.Pending,
            Preview = new AgentRevisionPreview
            {
                Id = PreviewId,
                Changes = new AgentRevisionChangeSet { BaseRevisionId = baseline.Revision.RevisionId },
                Baseline = baseline,
                Candidate = Revision(),
                Evaluation = new AgentEvaluationResult
                {
                    Decision = AgentEvaluationDecision.Accepted,
                    Reason = "The stored proposal result.",
                    Goals = goals,
                    Gates = gates ?? []
                }
            }
        };
    }

    private static AgentEvaluationRevision Revision() => new()
    {
        Revision = new AgentDeckRevision { RevisionId = Guid.NewGuid() },
        Validation = new AgentDeckValidationResult
        {
            Status = AgentDeckValidationStatus.Pass,
            TotalCardCount = 100,
            Failures = [],
            Unknowns = []
        }
    };

    private static AgentWorkbenchProposal Map(AgentStoredProposal stored) =>
        AgentProposalViewMapper.MapProposal(
            AgentProposalSource.FromStored(stored, new Dictionary<Guid, string>()), stored.BaseRevisionId, id => id.ToString());
}
