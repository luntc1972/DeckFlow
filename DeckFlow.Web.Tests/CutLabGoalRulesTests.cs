using DeckFlow.Core.CutLab;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Tests for matching metric labels against the corresponding goal turn.</summary>
public sealed class CutLabGoalRulesTests
{
    [Theory]
    [InlineData(CutLabMetricKind.CommanderByTurn, 2, 3, 4)]
    [InlineData(CutLabMetricKind.EngineByTurn, 3, 2, 4)]
    [InlineData(CutLabMetricKind.RepresentativeLineByTurn, 4, 2, 3)]
    public void MatchesGoalTurn_DistinctGoalTurns_MatchesOnlyOwnTurn(CutLabMetricKind kind, int ownTurn, int otherTurn, int thirdTurn)
    {
        var goals = new CutLabGoalSettings
        {
            CommanderByTurn = 2,
            EngineByTurn = 3,
            RepresentativeLineByTurn = 4,
        };
        var metric = new CutLabMetricValue
        {
            Kind = kind,
            Label = CutLabGoalRules.FormatGoalLabel(kind, ownTurn),
        };

        Assert.True(CutLabGoalRules.MatchesGoalTurn(metric, goals));
        Assert.False(CutLabGoalRules.MatchesGoalTurn(metric with { Label = CutLabGoalRules.FormatGoalLabel(kind, otherTurn) }, goals));
        Assert.False(CutLabGoalRules.MatchesGoalTurn(metric with { Label = CutLabGoalRules.FormatGoalLabel(kind, thirdTurn) }, goals));
    }
}
