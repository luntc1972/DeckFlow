using System.Text.Json;
using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentRunContractTests
{
    private static readonly Guid Commander = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Card = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly DateTimeOffset Started = DateTimeOffset.UnixEpoch;
    private static readonly AgentBudget Budget = new()
    {
        Observations = 30,
        Proposals = 12,
        AcceptedRevisions = 6,
        Duration = TimeSpan.FromMinutes(20)
    };

    [Fact]
    public void Init_ContradictoryConstraints_Rejects()
    {
        var request = Request() with
        {
            Constraints = new AgentConstraints { LockedCards = [Entry(Card, 2)], ProhibitedCards = [Card] }
        };
        Assert.Equal(AgentErrorCode.ContradictoryConstraints, Init(request).Error);
        Assert.Null(Init(request).Spec);
    }

    [Fact]
    public void Init_BracketHardConstraint_Rejects()
    {
        var result = Init(Request() with { Goals = [new AgentGoal { Kind = AgentGoalKind.Bracket, IsHard = true }] });
        Assert.Equal(AgentErrorCode.UnsupportedHardCriterion, result.Error);
        Assert.Null(result.Spec);
        Assert.NotNull(Init(Request() with { ToolSettings = new AgentToolSettings { Bracket = 3 } }).Spec);
    }

    [Fact]
    public void Init_TrimDefaultsToOriginalPool_SealsQuantities()
    {
        var entries = new[] { Entry(Card, 2), Entry(Commander, 1, AgentZone.CommandZone) };
        var spec = Assert.IsType<AgentRunSpec>(Init(Request() with { InitialDeck = entries }).Spec);
        entries[0] = Entry(Card, 99);
        Assert.Equal(AgentPoolMode.OriginalOnly, spec.Pool.Mode);
        Assert.True(spec.Pool.RemovalsOnly);
        Assert.Equal(2, spec.Pool.Entries.Single(e => e.CardId == Card).Quantity);
        Assert.Equal(AgentZone.CommandZone, spec.Pool.Entries.Single(e => e.CardId == Commander).Zone);
        Assert.Equal(spec.Pool, spec.Authorization.Pool);
        Assert.Equal(AgentErrorCode.UnsupportedPool, Init(Request() with
        {
            PoolMode = AgentPoolMode.AllLegal,
            ApproveAllLegal = true
        }).Error);
    }

    [Fact]
    public void Init_ModelBudgetOverride_Rejects()
    {
        Assert.Equal(AgentErrorCode.UserAuthorizationRequired, Init(Request() with
        {
            Initiator = AgentAuthority.Model
        }).Error);
        Assert.Equal(AgentErrorCode.BudgetOverrideForbidden, Init(Request() with
        {
            BudgetOverride = Budget with { Observations = 999 }
        }).Error);
    }

    [Fact]
    public void Init_UnsupportedProviderOrGoal_Rejects()
    {
        Assert.Equal(AgentErrorCode.UnsupportedProvider, Init(Request() with
        {
            Providers = [new AgentProviderPermission { Provider = (AgentProvider)999 }]
        }).Error);
        Assert.Equal(AgentErrorCode.UnsupportedGoal, Init(Request() with
        {
            Goals = [new AgentGoal { Kind = (AgentGoalKind)999 }]
        }).Error);
    }

    [Fact]
    public void Init_ExplicitAllLegalPool_RecordsAuthorization()
    {
        var request = Request() with { Mode = AgentMode.Tune, PoolMode = AgentPoolMode.AllLegal };
        Assert.Equal(AgentErrorCode.UserAuthorizationRequired, Init(request).Error);
        var spec = Assert.IsType<AgentRunSpec>(Init(request with { ApproveAllLegal = true }).Spec);
        Assert.Equal(AgentPoolMode.AllLegal, spec.Authorization.Pool.Mode);
        Assert.True(spec.Authorization.Pool.ExplicitUserApproval);
        Assert.Equal(AgentAuthority.User, spec.Authorization.AuthorizedBy);
        Assert.Equal(spec.InitialDeckHash, spec.Authorization.InputHash);
        Assert.Equal(spec.RunId, spec.Authorization.RunFamilyId);
        Assert.Equal(Budget, spec.Authorization.Budget.Limits);
        Assert.Equal(Started.Add(Budget.Duration), spec.Authorization.Budget.Deadline);
    }

    [Fact]
    public void Init_MissingUserBudgetFile_Rejects()
    {
        Assert.Equal(AgentErrorCode.MissingUserBudgetFile, Init(Request() with { BudgetFilePath = null }).Error);
        Assert.Equal(AgentErrorCode.MissingUserBudgetFile, AgentRunInitializer.Initialize(Request(), new BudgetFiles(null), Started).Error);
    }

    [Fact]
    public void CostTable_NestedRequestCap_FailsCharged()
    {
        var allowed = AgentCostTable.Observation(4);
        var denied = AgentCostTable.Observation(5);
        Assert.Null(allowed.Error);
        Assert.Equal(AgentErrorCode.NestedRequestCap, denied.Error);
        Assert.Equal(1, denied.Cost.Observations);
        Assert.Equal(allowed.Cost, denied.Cost);
        Assert.Equal(1, AgentCostTable.For(AgentOperation.Preview).Proposals);
        Assert.Equal(1, AgentCostTable.For(AgentOperation.Apply).AcceptedRevisions);
        Assert.Equal(0, AgentCostTable.For(AgentOperation.Rollback).AcceptedRevisions);
    }

    [Fact]
    public void Schema_V1_P0IntentPresent_P1FieldsAbsent()
    {
        var spec = Assert.IsType<AgentRunSpec>(Init(Request() with
        {
            CardIntents =
            [
                new AgentCardIntent
                {
                    CardId = Card,
                    Roles = ["combo resource"],
                    IntendedZone = AgentZone.MainDeck,
                    IntendedUse = "combo",
                    CastIntent = AgentCastIntent.Conditional,
                    Authority = AgentAuthority.User,
                    Required = true
                }
            ]
        }).Spec);
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(spec, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        var root = document.RootElement;
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        var intent = root.GetProperty("cardIntents")[0];
        Assert.True(intent.GetProperty("required").GetBoolean());
        Assert.Equal("combo resource", intent.GetProperty("roles")[0].GetString());
        Assert.True(intent.TryGetProperty("intendedZone", out _));
        Assert.True(intent.TryGetProperty("intendedUse", out _));
        Assert.True(intent.TryGetProperty("castIntent", out _));
        Assert.Equal(AgentCastabilityBasis.Unadjusted, spec.CastabilityBasis);
        foreach (var name in new[] { "strategicProfile", "primaryPlan", "secondaryPlan", "engines", "resourceFlow", "commanderDependency", "vulnerabilities" })
        {
            Assert.False(root.TryGetProperty(name, out _), $"P1 field {name} must not ship in v1.");
        }
    }

    private static AgentRunInitRequest Request() => new()
    {
        Initiator = AgentAuthority.User,
        Mode = AgentMode.Trim,
        InitialDeckHash = "initial-hash",
        InitialDeck = [Entry(Card, 2), Entry(Commander, 1, AgentZone.CommandZone)],
        Commanders = [new AgentCommanderSlot { CardId = Commander, Slot = 1 }],
        BudgetFilePath = "user-budget.json"
    };

    private static AgentCardQuantity Entry(Guid id, int quantity, AgentZone zone = AgentZone.MainDeck) =>
        new() { CardId = id, Quantity = quantity, Zone = zone };

    private static AgentRunInitResult Init(AgentRunInitRequest request) =>
        AgentRunInitializer.Initialize(request, new BudgetFiles(new AgentUserBudgetFile { Limits = Budget, ContentHash = "budget-hash" }), Started);

    private sealed class BudgetFiles(AgentUserBudgetFile? file) : IAgentUserBudgetFiles
    {
        public AgentUserBudgetFile? Read(string path) => file;
    }
}
