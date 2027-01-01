using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Core.Tests;

public sealed class AgentWorkbenchCatalogTests
{
    [Fact]
    public void CatalogHasExactlyOneRowPerOperation()
    {
        Assert.Equal(Enum.GetValues<AgentWorkbenchOperation>(),
            AgentWorkbenchOperationCatalog.Rows.Select(row => row.Operation).Order().ToArray());
    }

    [Fact]
    public void AvailabilityMatchesEveryModePoolAndCallerCombination()
    {
        foreach (var operation in Enum.GetValues<AgentWorkbenchOperation>())
            foreach (var mode in Enum.GetValues<AgentMode>())
                foreach (var pool in Enum.GetValues<AgentPoolMode>())
                    foreach (var caller in Enum.GetValues<AgentWorkbenchCaller>())
                    {
                        var allowed = mode != AgentMode.Build && (operation switch
                        {
                            AgentWorkbenchOperation.DraftRunSpec or AgentWorkbenchOperation.Initialize => caller == AgentWorkbenchCaller.Owner,
                            AgentWorkbenchOperation.Import => mode == AgentMode.Analyze && caller == AgentWorkbenchCaller.Owner,
                            AgentWorkbenchOperation.CompareAnalyze => mode == AgentMode.Analyze,
                            AgentWorkbenchOperation.Apply or AgentWorkbenchOperation.Rollback or AgentWorkbenchOperation.Finish =>
                                mode is AgentMode.Tune or AgentMode.Trim,
                            AgentWorkbenchOperation.Discover => mode != AgentMode.Trim || pool != AgentPoolMode.OriginalOnly,
                            _ => true
                        });

                        Assert.Equal(allowed, AgentWorkbenchOperationCatalog.IsAllowed(operation, mode, pool, caller));
                    }
    }

    [Fact]
    public void SwapTestUsesItsCliNameAndRespectsModeAndPool()
    {
        Assert.Equal("swap-test", AgentObservationTool.SwapTest.ToCliName());
        foreach (var mode in Enum.GetValues<AgentMode>())
            foreach (var pool in Enum.GetValues<AgentPoolMode>())
            {
                bool allowed = mode == AgentMode.Analyze
                    || (mode == AgentMode.Tune && pool is AgentPoolMode.ApprovedList or AgentPoolMode.AllLegal);
                Assert.Equal(allowed, AgentWorkbenchOperationCatalog.IsToolAllowed(AgentObservationTool.SwapTest, mode, pool));
            }
    }

    [Fact]
    public void CandidatesAndDiscoverRespectPoolRestrictions()
    {
        foreach (var mode in Enum.GetValues<AgentMode>())
            foreach (var pool in Enum.GetValues<AgentPoolMode>())
            {
                Assert.Equal(mode != AgentMode.Build && pool != AgentPoolMode.OriginalOnly,
                    AgentWorkbenchOperationCatalog.IsToolAllowed(AgentObservationTool.Candidates, mode, pool));
                Assert.Equal(mode != AgentMode.Build && (mode != AgentMode.Trim || pool != AgentPoolMode.OriginalOnly),
                    AgentWorkbenchOperationCatalog.IsToolAllowed(AgentObservationTool.Discover, mode, pool));
            }
    }

    [Fact]
    public void IsToolAllowed_SwapTest_RequiresAnalyzeOrTuneWithAnIncomingPool()
    {
        foreach (var mode in Enum.GetValues<AgentMode>())
            foreach (var pool in Enum.GetValues<AgentPoolMode>())
                Assert.Equal(mode == AgentMode.Analyze || (mode == AgentMode.Tune && pool != AgentPoolMode.OriginalOnly),
                    AgentWorkbenchOperationCatalog.IsToolAllowed(AgentObservationTool.SwapTest, mode, pool));

        Assert.Equal("swap-test", AgentObservationTool.SwapTest.ToCliName());
    }

    [Theory]
    [InlineData(AgentWorkbenchOperation.DraftRunSpec, AgentWorkbenchChargedCounter.None, AgentWorkbenchExhaustionGate.None, null)]
    [InlineData(AgentWorkbenchOperation.Initialize, AgentWorkbenchChargedCounter.None, AgentWorkbenchExhaustionGate.None, null)]
    [InlineData(AgentWorkbenchOperation.Status, AgentWorkbenchChargedCounter.None, AgentWorkbenchExhaustionGate.None, null)]
    [InlineData(AgentWorkbenchOperation.Observe, AgentWorkbenchChargedCounter.Observation, AgentWorkbenchExhaustionGate.AnyCounter, null)]
    [InlineData(AgentWorkbenchOperation.Discover, AgentWorkbenchChargedCounter.Observation, AgentWorkbenchExhaustionGate.AnyCounter, null)]
    [InlineData(AgentWorkbenchOperation.Preview, AgentWorkbenchChargedCounter.Proposal, AgentWorkbenchExhaustionGate.DeadlineOnly,
        AgentWorkbenchChargedCounter.Observation)]
    [InlineData(AgentWorkbenchOperation.Apply, AgentWorkbenchChargedCounter.AcceptedRevision, AgentWorkbenchExhaustionGate.AcceptedRevisions, null)]
    [InlineData(AgentWorkbenchOperation.Reject, AgentWorkbenchChargedCounter.None, AgentWorkbenchExhaustionGate.None, null)]
    [InlineData(AgentWorkbenchOperation.Rollback, AgentWorkbenchChargedCounter.Proposal, AgentWorkbenchExhaustionGate.AnyCounter, null)]
    [InlineData(AgentWorkbenchOperation.Import, AgentWorkbenchChargedCounter.Proposal, AgentWorkbenchExhaustionGate.Proposals,
        AgentWorkbenchChargedCounter.Observation)]
    [InlineData(AgentWorkbenchOperation.CompareAnalyze, AgentWorkbenchChargedCounter.None, AgentWorkbenchExhaustionGate.None, null)]
    [InlineData(AgentWorkbenchOperation.CompareRevisions, AgentWorkbenchChargedCounter.Observation, AgentWorkbenchExhaustionGate.AnyCounter, null)]
    [InlineData(AgentWorkbenchOperation.Finish, AgentWorkbenchChargedCounter.None, AgentWorkbenchExhaustionGate.None, null)]
    [InlineData(AgentWorkbenchOperation.Ruling, AgentWorkbenchChargedCounter.None, AgentWorkbenchExhaustionGate.None, null)]
    public void RuleReportsChargeAndEnforcesItsGate(AgentWorkbenchOperation operation, AgentWorkbenchChargedCounter charge,
        AgentWorkbenchExhaustionGate gate, AgentWorkbenchChargedCounter? secondCharge)
    {
        var rule = AgentWorkbenchOperationCatalog.GetRule(operation);
        Assert.Equal(charge, AgentWorkbenchOperationCatalog.ChargeFor(operation, ownerAuthorized: false));
        Assert.Equal(gate, rule.ExhaustionGate);
        Assert.Equal(secondCharge, rule.ConditionalSecondCharge);

        Assert.False(IsBlocked(operation));
        Assert.Equal(gate != AgentWorkbenchExhaustionGate.None, IsBlocked(operation, deadlinePassed: true));
        Assert.Equal(gate == AgentWorkbenchExhaustionGate.AnyCounter, IsBlocked(operation, observations: true));
        Assert.Equal(gate is AgentWorkbenchExhaustionGate.AnyCounter or AgentWorkbenchExhaustionGate.Proposals,
            IsBlocked(operation, proposals: true));
        Assert.Equal(gate is AgentWorkbenchExhaustionGate.AnyCounter or AgentWorkbenchExhaustionGate.AcceptedRevisions,
            IsBlocked(operation, acceptedRevisions: true));
    }

    [Fact]
    public void RollbackOnlyBypassesBudgetWhenOwnerAuthorized()
    {
        Assert.False(AgentWorkbenchOperationCatalog.GetRule(AgentWorkbenchOperation.Rollback).OwnerOnly);
        Assert.Equal(new AgentCost(), AgentCostTable.For(AgentOperation.Rollback));
        Assert.Equal(AgentWorkbenchChargedCounter.None,
            AgentWorkbenchOperationCatalog.ChargeFor(AgentWorkbenchOperation.Rollback, ownerAuthorized: true));
        Assert.False(IsBlocked(AgentWorkbenchOperation.Rollback, true, true, true, true, ownerAuthorized: true));
        Assert.True(IsBlocked(AgentWorkbenchOperation.Rollback, true, true, true, true, ownerAuthorized: false));
    }

    [Theory]
    [InlineData(AgentWorkbenchOperation.Observe, AgentOperation.Observe)]
    [InlineData(AgentWorkbenchOperation.Discover, AgentOperation.Observe)]
    [InlineData(AgentWorkbenchOperation.CompareRevisions, AgentOperation.Observe)]
    [InlineData(AgentWorkbenchOperation.Preview, AgentOperation.Preview)]
    [InlineData(AgentWorkbenchOperation.Apply, AgentOperation.Apply)]
    [InlineData(AgentWorkbenchOperation.Status, AgentOperation.Status)]
    [InlineData(AgentWorkbenchOperation.Reject, AgentOperation.Reject)]
    [InlineData(AgentWorkbenchOperation.Finish, AgentOperation.Finish)]
    public void MappedPrimaryChargesMatchCoreCostTable(AgentWorkbenchOperation operation, AgentOperation coreOperation)
    {
        var actual = AgentWorkbenchOperationCatalog.ChargeFor(operation, ownerAuthorized: false) switch
        {
            AgentWorkbenchChargedCounter.Observation => new AgentCost { Observations = 1 },
            AgentWorkbenchChargedCounter.Proposal => new AgentCost { Proposals = 1 },
            AgentWorkbenchChargedCounter.AcceptedRevision => new AgentCost { AcceptedRevisions = 1 },
            AgentWorkbenchChargedCounter.None => new AgentCost(),
            _ => throw new InvalidOperationException()
        };

        Assert.Equal(AgentCostTable.For(coreOperation), actual);
    }

    private static bool IsBlocked(AgentWorkbenchOperation operation, bool observations = false, bool proposals = false,
        bool acceptedRevisions = false, bool deadlinePassed = false, bool ownerAuthorized = false) =>
        AgentWorkbenchOperationCatalog.IsBlockedByBudget(operation, new AgentBudgetSnapshot
        {
            Observations = new AgentBudgetCounterSnapshot { Exhausted = observations },
            Proposals = new AgentBudgetCounterSnapshot { Exhausted = proposals },
            AcceptedRevisions = new AgentBudgetCounterSnapshot { Exhausted = acceptedRevisions }
        }, deadlinePassed, ownerAuthorized);
}
