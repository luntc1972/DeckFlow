using DeckFlow.Core.Agent;
using DeckFlow.Studio.Models.Agent;

namespace DeckFlow.Studio.Tests;

public sealed class AgentRevisionExportTests
{
    private static readonly Guid RevisionId = new("4db7e852-9901-4f30-939b-c9126a21b44e");
    private static readonly AgentEvaluationRow PassingGate =
        new("Deck validation", AgentDisplayStatus.Pass, null, null, AgentGoalUnit.PercentagePoints);
    private static readonly AgentWorkbenchSnapshot Satisfied = new(false,
        new("run", "Fixture run", [], AgentMode.Tune, "Revision 01", 0, 100, "Finalized",
            "Local", "Supervised", AgentPoolMode.OriginalOnly),
        [], [], [PassingGate], [], [], [], [])
    {
        CurrentRevisionId = RevisionId.ToString(),
        SelectedFinalRevisionId = RevisionId,
        StoppingReason = AgentEvaluationStoppingReason.Satisfied,
        UnmetGoals = []
    };

    [Fact]
    public void FromSnapshot_SatisfiedSelectedFinalRevision_ReturnsPass() =>
        AssertStatus(AgentDisplayStatus.Pass, Satisfied);

    [Fact]
    public void FromSnapshot_AlreadySatisfiedSelectedFinalRevision_ReturnsPass() =>
        AssertStatus(AgentDisplayStatus.Pass, Satisfied with { StoppingReason = AgentEvaluationStoppingReason.AlreadySatisfied });

    [Fact]
    public void FromSnapshot_RevisionIsNotSelectedFinal_ReturnsProvisional() =>
        AssertStatus(AgentDisplayStatus.Provisional, Satisfied with { SelectedFinalRevisionId = Guid.Empty });

    [Fact]
    public void FromSnapshot_StoppingReasonIsNull_ReturnsProvisional() =>
        AssertStatus(AgentDisplayStatus.Provisional, Satisfied with { StoppingReason = null });

    [Fact]
    public void FromSnapshot_StoppingReasonIsExhausted_ReturnsProvisional() =>
        AssertStatus(AgentDisplayStatus.Provisional, Satisfied with { StoppingReason = AgentEvaluationStoppingReason.Exhausted });

    [Theory]
    [InlineData(AgentDisplayStatus.Unknown)]
    [InlineData(AgentDisplayStatus.Inherited)]
    public void FromSnapshot_UnknownOrInheritedGate_ReturnsProvisional(AgentDisplayStatus status) =>
        AssertStatus(AgentDisplayStatus.Provisional, Satisfied with { Gates = [PassingGate, PassingGate with { Status = status }] });

    [Fact]
    public void FromSnapshot_UnverifiedGate_ReturnsProvisional() =>
        AssertStatus(AgentDisplayStatus.Provisional, Satisfied with { UnverifiedGates = [PassingGate] });

    [Fact]
    public void FromSnapshot_UnmetGoal_ReturnsProvisional() =>
        AssertStatus(AgentDisplayStatus.Provisional, Satisfied with
        {
            UnmetGoals = [new() { Kind = AgentGoalKind.DeckCount, Reason = "Deck count does not meet the goal." }]
        });

    [Fact]
    public void FromSnapshot_UnmetGoalsUnavailable_ReturnsProvisional() =>
        AssertStatus(AgentDisplayStatus.Provisional, Satisfied with { UnmetGoals = null });

    [Fact]
    public void FromSnapshot_EvidenceGap_ReturnsProvisional() =>
        AssertStatus(AgentDisplayStatus.Provisional, Satisfied with { FinishEvidenceGaps = ["Bracket evidence is unavailable."] });

    [Fact]
    public void FromSnapshot_FailingGate_ReturnsFail() =>
        AssertStatus(AgentDisplayStatus.Fail, Satisfied with
        {
            Gates = [PassingGate, PassingGate with { Status = AgentDisplayStatus.Fail }]
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FromSnapshot_RejectedRevisionWithOrWithoutGates_ReturnsFail(bool hasGates) =>
        AssertStatus(AgentDisplayStatus.Fail, Satisfied with
        {
            CurrentRevisionStatus = AgentDisplayStatus.Fail,
            Gates = hasGates ? [PassingGate] : []
        });

    [Fact]
    public void FromSnapshot_NoGates_ReturnsUnknown() =>
        AssertStatus(AgentDisplayStatus.Unknown, Satisfied with { Gates = [] });

    [Fact]
    public void FromSnapshot_AlreadySatisfiedSelectedFinalRevisionWithNoGates_ReturnsUnknown() =>
        AssertStatus(AgentDisplayStatus.Unknown, Satisfied with
        {
            StoppingReason = AgentEvaluationStoppingReason.AlreadySatisfied,
            Gates = []
        });

    private static void AssertStatus(AgentDisplayStatus expected, AgentWorkbenchSnapshot snapshot)
    {
        var revision = AgentRevisionExport.FromSnapshot(snapshot);

        Assert.NotNull(revision);
        Assert.Equal(expected, revision.Status);
    }
}
