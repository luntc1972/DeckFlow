using System.Reflection;
using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Commander;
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
        var lockVsProhibited = Init(request);
        Assert.Equal(AgentErrorCode.ContradictoryConstraints, lockVsProhibited.Error);
        Assert.Null(lockVsProhibited.Spec);

        var conflictingLocks = Init(Request() with
        {
            Constraints = new AgentConstraints { LockedCards = [Entry(Card, 1), Entry(Card, 2)] }
        });
        Assert.Equal(AgentErrorCode.ContradictoryConstraints, conflictingLocks.Error);
        Assert.Null(conflictingLocks.Spec);

        var duplicateLocks = Init(Request() with
        {
            Constraints = new AgentConstraints { LockedCards = [Entry(Card, 1), Entry(Card, 1)] }
        });
        Assert.Equal(AgentErrorCode.InvalidRunInput, duplicateLocks.Error);
        Assert.Null(duplicateLocks.Spec);

        Assert.Equal(AgentErrorCode.InvalidRunInput, Init(Request() with
        {
            Constraints = new AgentConstraints { LockedCards = [Entry(Card, 0), Entry(Card, 1)] }
        }).Error);

        var main = Entry(Card, 1);
        var command = Entry(Card, 2, AgentZone.CommandZone);
        var package = new AgentRequiredPackage { Id = "first", Cards = [main, command] };
        Assert.NotNull(Init(Request() with
        {
            Constraints = new AgentConstraints
            {
                LockedCards = [main, command],
                RequiredPackages = [package, new AgentRequiredPackage { Id = "second", Cards = [main] }]
            }
        }).Spec);

        Assert.Equal(AgentErrorCode.InvalidRunInput, Init(Request() with
        {
            Constraints = new AgentConstraints { RequiredPackages = [package with { Cards = [main, main] }] }
        }).Error);
        Assert.Equal(AgentErrorCode.ContradictoryConstraints, Init(Request() with
        {
            Constraints = new AgentConstraints { LockedCards = [Entry(Card, 2)], RequiredPackages = [package] }
        }).Error);
        Assert.Equal(AgentErrorCode.ContradictoryConstraints, Init(Request() with
        {
            Constraints = new AgentConstraints
            {
                RequiredPackages = [package, new AgentRequiredPackage { Id = "second", Cards = [Entry(Card, 2)] }]
            }
        }).Error);
    }

    [Fact]
    public void Init_BracketHardConstraint_Rejects()
    {
        var result = Init(Request() with
        {
            Goals = [new AgentGoal { Kind = AgentGoalKind.Bracket, Unit = AgentGoalUnit.Count, Ceiling = 2, IsHard = true }]
        });
        Assert.Equal(AgentErrorCode.UnsupportedHardCriterion, result.Error);
        Assert.Null(result.Spec);
        Assert.NotNull(Init(Request() with { ToolSettings = new AgentToolSettings { Bracket = 3 } }).Spec);
    }

    [Fact]
    public void Init_TrimDefaultsToOriginalPool_SealsQuantities()
    {
        var entries = new[] { Entry(Card, 2), Entry(AgentRunContractTests.Commander, 1, AgentZone.CommandZone) };
        var spec = Assert.IsType<AgentRunSpec>(Init(Request() with { InitialDeck = entries }).Spec);
        entries[0] = Entry(Card, 99);
        Assert.Equal(AgentPoolMode.OriginalOnly, spec.Pool.Mode);
        Assert.True(spec.Pool.RemovalsOnly);
        Assert.Equal(2, spec.Pool.Entries.Single(e => e.CardId == Card).Quantity);
        Assert.Equal(AgentZone.CommandZone, spec.Pool.Entries.Single(e => e.CardId == AgentRunContractTests.Commander).Zone);
        var authorizedPool = spec.Authorization.Pool;
        Assert.Equal(AgentPoolMode.OriginalOnly, authorizedPool.Mode);
        Assert.True(authorizedPool.RemovalsOnly);
        Assert.False(authorizedPool.ExplicitUserApproval);
        Assert.Collection(authorizedPool.Entries,
            entry => Assert.Equal(Entry(Card, 2), entry),
            entry => Assert.Equal(Entry(AgentRunContractTests.Commander, 1, AgentZone.CommandZone), entry));
        Assert.Collection(authorizedPool.OriginalEntries,
            entry => Assert.Equal(Entry(Card, 2), entry),
            entry => Assert.Equal(Entry(AgentRunContractTests.Commander, 1, AgentZone.CommandZone), entry));
        Assert.Equal(AgentErrorCode.UnsupportedPool, Init(Request() with
        {
            PoolMode = AgentPoolMode.AllLegal,
            ApproveAllLegal = true
        }).Error);

        var approved = Request() with
        {
            Mode = AgentMode.Tune,
            PoolMode = AgentPoolMode.ApprovedList,
            ApprovedPool = [Entry(Card, 1)]
        };
        Assert.NotNull(Init(approved).Spec);
        foreach (var quantity in new[] { 0, -1 })
        {
            Assert.Equal(AgentErrorCode.InvalidRunInput, Init(Request() with
            {
                InitialDeck = [Entry(Card, quantity), Entry(AgentRunContractTests.Commander, 1, AgentZone.CommandZone)]
            }).Error);
            Assert.Equal(AgentErrorCode.InvalidRunInput, Init(approved with
            {
                ApprovedPool = [Entry(Card, quantity)]
            }).Error);
            Assert.Equal(AgentErrorCode.InvalidRunInput, Init(Request() with
            {
                Constraints = new AgentConstraints { LockedCards = [Entry(Card, quantity)] }
            }).Error);
            Assert.Equal(AgentErrorCode.InvalidRunInput, Init(Request() with
            {
                Constraints = new AgentConstraints
                {
                    RequiredPackages = [new AgentRequiredPackage { Cards = [Entry(Card, quantity)] }]
                }
            }).Error);
            Assert.Equal(AgentErrorCode.InvalidRunInput, Init(Request() with
            {
                Constraints = new AgentConstraints { LegalQuantityExceptions = [Entry(Card, quantity)] }
            }).Error);
        }

        Assert.Equal(AgentErrorCode.InvalidRunInput, Init(Request() with
        {
            InitialDeck = [Entry(Card, 1), Entry(Card, 1), Entry(AgentRunContractTests.Commander, 1, AgentZone.CommandZone)]
        }).Error);
        Assert.Equal(AgentErrorCode.InvalidRunInput, Init(approved with
        {
            ApprovedPool = [Entry(Card, 1), Entry(Card, 2)]
        }).Error);
        Assert.Equal(AgentErrorCode.InvalidRunInput, Init(Request() with
        {
            Constraints = new AgentConstraints { LegalQuantityExceptions = [Entry(Card, 1), Entry(Card, 1)] }
        }).Error);
        Assert.Equal(AgentErrorCode.InvalidRunInput, Init(Request() with
        {
            Constraints = new AgentConstraints
            {
                RequiredPackages = [new AgentRequiredPackage { Cards = [Entry(Card, 1), Entry(Card, 1)] }]
            }
        }).Error);
        Assert.Equal(AgentErrorCode.UnsupportedPool, Init(approved with { ApprovedPool = [] }).Error);
        Assert.Equal(AgentErrorCode.InvalidRunInput, Init(Request() with { Commanders = [] }).Error);
        var twoCommanders = Request() with
        {
            InitialDeck = [Entry(AgentRunContractTests.Commander, 1, AgentZone.CommandZone), Entry(Card, 1, AgentZone.CommandZone)]
        };
        Assert.Equal(AgentErrorCode.InvalidRunInput, Init(twoCommanders with
        {
            Commanders =
            [
                new AgentCommanderSlot { CardId = AgentRunContractTests.Commander, Slot = 1 },
                new AgentCommanderSlot { CardId = Card, Slot = 1 }
            ]
        }).Error);
        Assert.Equal(AgentErrorCode.InvalidRunInput, Init(Request() with
        {
            Commanders =
            [
                new AgentCommanderSlot { CardId = AgentRunContractTests.Commander, Slot = 1 },
                new AgentCommanderSlot { CardId = AgentRunContractTests.Commander, Slot = 2 }
            ]
        }).Error);
        foreach (var slot in new[] { 0, 3 })
        {
            Assert.Equal(AgentErrorCode.InvalidRunInput, Init(Request() with
            {
                Commanders = [new AgentCommanderSlot { CardId = AgentRunContractTests.Commander, Slot = slot }]
            }).Error);
        }

        foreach (var mode in new[] { AgentMode.Trim, AgentMode.Tune })
        {
            Assert.Equal(AgentErrorCode.InvalidRunInput, Init(Request() with
            {
                Mode = mode,
                InitialDeck = [Entry(Card, 2)]
            }).Error);
            Assert.Equal(AgentErrorCode.InvalidRunInput, Init(Request() with
            {
                Mode = mode,
                InitialDeck = [Entry(Card, 2), Entry(AgentRunContractTests.Commander, 1)]
            }).Error);
        }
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
        Assert.Equal(AgentErrorCode.UnsupportedProvider, Init(Request() with
        {
            Providers =
            [
                new AgentProviderPermission
                {
                    Provider = AgentProvider.ProductionCategories,
                    AllowedData = [AgentProviderData.CardId]
                }
            ]
        }).Error);
        Assert.Equal(AgentErrorCode.UnsupportedProvider, Init(Request() with
        {
            KnowledgeSource = AgentProvider.ProductionCategories
        }).Error);
        Assert.Equal(AgentErrorCode.UnsupportedGoal, Init(Request() with
        {
            Goals =
            [
                new AgentGoal
                {
                    Kind = AgentGoalKind.Castability,
                    Unit = AgentGoalUnit.Count
                }
            ]
        }).Error);

        foreach (var kind in new[] { AgentGoalKind.RoleCount, AgentGoalKind.DeckCount })
        {
            var goal = new AgentGoal { Kind = kind, Unit = AgentGoalUnit.Count };
            Assert.NotNull(Init(Request() with { Goals = [goal] }).Spec);
            Assert.Equal(AgentErrorCode.UnsupportedGoal, Init(Request() with
            {
                Goals = [goal with { Unit = AgentGoalUnit.PercentagePoints }]
            }).Error);
            Assert.Equal(AgentErrorCode.UnsupportedGoal, Init(Request() with
            {
                Goals = [goal with { Direction = (AgentGoalDirection)999 }]
            }).Error);
            Assert.Equal(AgentErrorCode.UnsupportedGoal, Init(Request() with
            {
                Goals = [goal with { MinimumImprovement = -1 }]
            }).Error);
            Assert.Equal(AgentErrorCode.UnsupportedGoal, Init(Request() with
            {
                Goals = [goal with { RegressionTolerance = -1 }]
            }).Error);
        }

        foreach (var kind in new[] { AgentGoalKind.RequiredPackage, AgentGoalKind.StrategicAssessment })
        {
            var goal = new AgentGoal { Kind = kind, Unit = AgentGoalUnit.None };
            Assert.NotNull(Init(Request() with { Goals = [goal] }).Spec);
            var invalidGoals = new[]
            {
                goal with { Unit = AgentGoalUnit.Count },
                goal with { Floor = 1 },
                goal with { Ceiling = 1 },
                goal with { MinimumImprovement = 1 },
                goal with { RegressionTolerance = 1 }
            };
            foreach (var invalidGoal in invalidGoals)
            {
                Assert.Equal(AgentErrorCode.UnsupportedGoal, Init(Request() with { Goals = [invalidGoal] }).Error);
            }
        }
    }

    [Fact]
    public void Initialize_RoleCountGoalWithProductionCategoriesKnowledge_RejectsUnsupportedGoal()
    {
        var result = Init(Request() with
        {
            KnowledgeSource = AgentProvider.ProductionCategories,
            Providers = [new AgentProviderPermission { Provider = AgentProvider.ProductionCategories }],
            Goals = [new AgentGoal { Kind = AgentGoalKind.RoleCount, Subject = "draw", Unit = AgentGoalUnit.Count }]
        });

        Assert.Equal(AgentErrorCode.UnsupportedGoal, result.Error);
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
        Assert.Null(spec.ParentRunId);
        var child = Assert.IsType<AgentRunSpec>(Init(request with
        {
            ApproveAllLegal = true,
            ParentRun = spec
        }).Spec);
        Assert.NotEqual(spec.RunId, child.RunId);
        Assert.Equal(spec.RunId, child.ParentRunId);
        Assert.Equal(child.RunId, child.Authorization.RunFamilyId);
        Assert.NotEqual(spec.Authorization.RunFamilyId, child.Authorization.RunFamilyId);
        var grandchild = Assert.IsType<AgentRunSpec>(Init(request with
        {
            ApproveAllLegal = true,
            ParentRun = child
        }).Spec);
        Assert.NotEqual(child.RunId, grandchild.RunId);
        Assert.Equal(child.RunId, grandchild.ParentRunId);
        Assert.Equal(grandchild.RunId, grandchild.Authorization.RunFamilyId);
        Assert.NotEqual(child.Authorization.RunFamilyId, grandchild.Authorization.RunFamilyId);
        foreach (var invalidParent in new[] { new AgentRunSpec(), spec with { SchemaVersion = 3 } })
        {
            var rejected = Init(request with { ApproveAllLegal = true, ParentRun = invalidParent });
            Assert.Equal(AgentErrorCode.InvalidRunInput, rejected.Error);
            Assert.Null(rejected.Spec);
        }
        Assert.Equal(Budget, spec.Authorization.Budget.Limits);
        Assert.Equal(Started.Add(Budget.Duration), spec.Authorization.Budget.Deadline);
    }

    /// <summary>Rejects deck names that do not already meet the normalized format.</summary>
    [Theory]
    [InlineData("My-Deck")]
    [InlineData("bad name")]
    [InlineData("")]
    [InlineData("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx")]
    public void Init_InvalidDeckName_Rejects(string deckName)
    {
        var result = Init(Request() with { DeckName = deckName });

        Assert.Equal(AgentErrorCode.InvalidRunInput, result.Error);
        Assert.Null(result.Spec);
    }

    /// <summary>Accepts a named parent without inheriting its deck name.</summary>
    [Fact]
    public void Init_ParentWithVersionTwoDeckName_AcceptsWithoutInheritingName()
    {
        var parent = Assert.IsType<AgentRunSpec>(Init(Request() with { DeckName = "parent-deck" }).Spec);
        Assert.Equal(2, parent.SchemaVersion);

        var result = Init(Request() with { ParentRun = parent });

        Assert.Null(result.Error);
        var child = Assert.IsType<AgentRunSpec>(result.Spec);
        Assert.Equal(parent.RunId, child.ParentRunId);
        Assert.Null(child.DeckName);
        Assert.Equal(1, child.SchemaVersion);
    }

    /// <summary>Rejects parents whose sealed spec version and deck name disagree.</summary>
    [Theory]
    [InlineData(2, null)]
    [InlineData(1, "parent-deck")]
    [InlineData(2, "Parent-Deck")]
    public void Init_ParentWithInvalidDeckNameSchema_Rejects(int version, string? deckName)
    {
        var parent = Assert.IsType<AgentRunSpec>(Init(Request()).Spec);
        parent = parent with { SchemaVersion = version, DeckName = deckName };

        var result = Init(Request() with { ParentRun = parent });

        Assert.Equal(AgentErrorCode.InvalidRunInput, result.Error);
        Assert.Null(result.Spec);
    }

    [Fact]
    public void Init_MissingUserBudgetFile_Rejects()
    {
        Assert.Equal(AgentErrorCode.MissingUserBudgetFile, Init(Request() with { BudgetFilePath = null }).Error);
        Assert.Equal(AgentErrorCode.MissingUserBudgetFile, AgentRunInitializer.Initialize(Request(), new BudgetFiles(null), Started, () => CommanderRuleset.LoadEmbedded().RulesetId).Error);
    }

    /// <summary>Accepts only a sealed approved list for Build.</summary>
    [Theory]
    [InlineData(AgentPoolMode.OriginalOnly, AgentErrorCode.UnsupportedPool)]
    [InlineData(AgentPoolMode.AllLegal, AgentErrorCode.UnsupportedPool)]
    [InlineData(AgentPoolMode.ApprovedList, null)]
    public void Initialize_BuildMode_RequiresApprovedList(AgentPoolMode poolMode, AgentErrorCode? expected)
    {
        var request = BuildRequest() with
        {
            PoolMode = poolMode,
            ApproveAllLegal = poolMode == AgentPoolMode.AllLegal,
            ApprovedPool = poolMode == AgentPoolMode.ApprovedList ? [Entry(Card, 99)] : []
        };

        var result = Init(request);

        Assert.Equal(expected, result.Error);
        Assert.Equal(expected is null, result.Spec is not null);
    }

    /// <summary>Requires cards in the Build pool.</summary>
    [Fact]
    public void Initialize_BuildMode_RejectsEmptyApprovedPool()
    {
        Assert.Equal(AgentErrorCode.UnsupportedPool, Init(BuildRequest() with { ApprovedPool = [] }).Error);
    }

    /// <summary>Requires a sealed commander for Build.</summary>
    [Fact]
    public void Initialize_BuildMode_RequiresCommander()
    {
        Assert.Equal(AgentErrorCode.InvalidRunInput, Init(BuildRequest() with { Commanders = [] }).Error);
    }

    /// <summary>Requires an incomplete starting deck for Build.</summary>
    [Fact]
    public void Initialize_BuildMode_RejectsCompleteDeck()
    {
        var request = BuildRequest();
        Assert.Equal(AgentErrorCode.InvalidRunInput, Init(request with
        {
            InitialDeck = [.. request.InitialDeck, Entry(Card, 99)]
        }).Error);
    }

    /// <summary>Seals the restored Build batch cap by default.</summary>
    [Fact]
    public void Initialize_BuildMode_DefaultBatchLimitAdds25()
    {
        var spec = Assert.IsType<AgentRunSpec>(Init(BuildRequest()).Spec);

        Assert.Equal(25, spec.Authorization.BatchLimits.Adds);
        Assert.Equal(0, spec.Authorization.BatchLimits.Removes);
    }

    private static AgentRunInitRequest BuildRequest() => Request() with
    {
        Mode = AgentMode.Build,
        InitialDeck = [Entry(Commander, 1, AgentZone.CommandZone)],
        PoolMode = AgentPoolMode.ApprovedList,
        ApprovedPool = [Entry(Card, 99)],
        BatchLimits = null
    };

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
        // Deliberately fixed schema allow-list: even a new P0 property requires review.
        var allowed = new Dictionary<Type, string[]>
        {
            [typeof(AgentRunSpec)] = ["SchemaVersion", "RunId", "ParentRunId", "Mode", "Format", "Commanders", "InitialDeckHash",
                "InitialStrategy", "Goals", "Constraints", "CardIntents", "CandidateBoards", "DeckName", "ToolSettings", "CastabilityBasis",
                "Pool", "Authorization"],
            [typeof(AgentCandidateBoard)] = ["Kind", "CardIds"],
            [typeof(AgentCommanderSlot)] = ["CardId", "Slot"],
            [typeof(AgentGoal)] = ["Kind", "Subject", "Priority", "Unit", "Direction", "IsHard", "Floor", "Ceiling",
                "MinimumImprovement", "RegressionTolerance"],
            [typeof(AgentConstraints)] = ["LockedCards", "ProhibitedCards", "RequiredPackages", "LegalQuantityExceptions",
                "GameChangerCap", "RemovableRequiredIntentCards"],
            [typeof(AgentCardIntent)] = ["CardId", "Roles", "IntendedZone", "IntendedUse", "CastIntent", "Authority", "Required",
                "Confidence", "EvidenceIds"],
            [typeof(AgentToolSettings)] = ["Bracket", "Seed", "FeatureFlags", "Parameters", "CommanderRulesetId",
                "GameChangerCatalogSha256", "GameChangerCatalogEffectiveDate"],
            [typeof(AgentPoolSeal)] = ["Mode", "RemovalsOnly", "ExplicitUserApproval", "OriginalEntries", "Entries"],
            [typeof(AgentRunAuthorization)] = ["RunFamilyId", "AuthorizedBy", "InputHash", "Mode", "Pool", "Budget",
                "KnowledgeSource", "Providers", "BatchLimits"],
            [typeof(AgentCardQuantity)] = ["CardId", "Quantity", "Zone"],
            [typeof(AgentRequiredPackage)] = ["Id", "Cards", "RequiredConditions", "RequiresSpellbookEvidence"],
            [typeof(AgentBudgetSeal)] = ["Limits", "FilePath", "ContentHash", "StartedAt", "Deadline"],
            [typeof(AgentProviderPermission)] = ["Provider", "AllowedData", "ApprovedLocalPaths"],
            [typeof(AgentBatchLimits)] = ["Adds", "Removes"],
            [typeof(AgentBudget)] = ["Observations", "Proposals", "AcceptedRevisions", "Duration"]
        };
        var visited = new HashSet<Type>();
        AssertP0Shape(typeof(AgentRunSpec));
        Assert.All(allowed.Keys, type => Assert.Contains(type, visited));

        void AssertP0Shape(Type type)
        {
            if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal)
                || type == typeof(Guid) || type == typeof(DateTimeOffset) || type == typeof(TimeSpan))
            {
                return;
            }

            if (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(Nullable<>)
                || type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)
                || type.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)))
            {
                foreach (var argument in type.GetGenericArguments())
                {
                    AssertP0Shape(argument);
                }

                return;
            }

            if (!visited.Add(type))
            {
                return;
            }

            Assert.Contains(type, allowed.Keys);
            var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
            Assert.Equal(allowed[type].OrderBy(name => name, StringComparer.Ordinal),
                properties.Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal));
            foreach (var property in properties)
            {
                AssertP0Shape(property.PropertyType);
            }
        }
    }

    [Fact]
    public void Initialize_CandidateBoards_SealsOrderWithoutExpandingPool()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        Guid[] cardIds = [second, Card];
        AgentCandidateBoard[] boards =
        [
            Board(AgentCandidateBoardKind.Considering, cardIds),
            Board(AgentCandidateBoardKind.Maybeboard, first)
        ];
        var request = Request() with
        {
            CandidateBoards = boards,
            CanonicalCardIds = [Commander, Card, first, second]
        };

        var spec = Assert.IsType<AgentRunSpec>(Init(request).Spec);
        cardIds[0] = first;
        boards[1] = boards[0];

        Assert.NotNull(spec.CandidateBoards);
        Assert.Collection(spec.CandidateBoards,
            board =>
            {
                Assert.Equal(AgentCandidateBoardKind.Considering, board.Kind);
                Assert.Equal(new[] { second, Card }, board.CardIds);
            },
            board =>
            {
                Assert.Equal(AgentCandidateBoardKind.Maybeboard, board.Kind);
                Assert.Equal(new[] { first }, board.CardIds);
            });
        var originalPool = Assert.IsType<AgentRunSpec>(Init(Request()).Spec).Pool;
        Assert.Equal(originalPool.Mode, spec.Pool.Mode);
        Assert.Equal(originalPool.OriginalEntries, spec.Pool.OriginalEntries);
        Assert.Equal(originalPool.Entries, spec.Pool.Entries);
    }

    [Fact]
    public void Initialize_RepeatedCandidateBoardKind_Rejects() =>
        AssertInvalidBoards([Card],
            Board(AgentCandidateBoardKind.Sideboard, Card),
            Board(AgentCandidateBoardKind.Sideboard));

    [Fact]
    public void Initialize_UnknownCandidateCardId_Rejects() =>
        AssertInvalidBoards([Card], Board(AgentCandidateBoardKind.Sideboard, Guid.NewGuid()));

    [Fact]
    public void Initialize_RepeatedCardIdWithinCandidateBoard_Rejects() =>
        AssertInvalidBoards([Card], Board(AgentCandidateBoardKind.Sideboard, Card, Card));

    [Fact]
    public void Initialize_CommanderOnCandidateBoard_Rejects() =>
        AssertInvalidBoards([Commander], Board(AgentCandidateBoardKind.Sideboard, Commander));

    [Fact]
    public void Initialize_CandidateBoardsAtTotalCap_Accepts()
    {
        var ids = Enumerable.Range(0, AgentCostTable.MaxCandidateBoardCards).Select(_ => Guid.NewGuid()).ToArray();
        var split = ids.Length / 2;
        var sideboard = ids[..split];
        var considering = ids[split..];
        var request = Request() with
        {
            CanonicalCardIds = ids,
            CandidateBoards =
            [
                Board(AgentCandidateBoardKind.Sideboard, sideboard),
                Board(AgentCandidateBoardKind.Considering, considering)
            ]
        };

        var spec = Assert.IsType<AgentRunSpec>(Init(request).Spec);
        Assert.NotNull(spec.CandidateBoards);
        Assert.Collection(spec.CandidateBoards,
            board =>
            {
                Assert.Equal(AgentCandidateBoardKind.Sideboard, board.Kind);
                Assert.Equal(sideboard, board.CardIds);
            },
            board =>
            {
                Assert.Equal(AgentCandidateBoardKind.Considering, board.Kind);
                Assert.Equal(considering, board.CardIds);
            });
    }

    [Fact]
    public void Initialize_CandidateBoardsExceedTotalCap_Rejects()
    {
        var ids = Enumerable.Range(0, 251).Select(_ => Guid.NewGuid()).ToArray();
        AssertInvalidBoards(ids, Board(AgentCandidateBoardKind.Sideboard, ids[..125]),
            Board(AgentCandidateBoardKind.Considering, ids[125..]));
    }

    [Theory]
    [InlineData(AgentProviderData.CardName, false)]
    [InlineData(AgentProviderData.CardId, false)]
    [InlineData(AgentProviderData.CommanderName, true)]
    public void Initialize_UnsupportedEdhrecPermission_Rejects(AgentProviderData data, bool hasLocalPath)
    {
        var result = Init(Request() with
        {
            Providers =
            [
                new AgentProviderPermission
                {
                    Provider = AgentProvider.Edhrec,
                    AllowedData = [data],
                    ApprovedLocalPaths = hasLocalPath ? ["local.json"] : []
                }
            ]
        });

        Assert.Equal(AgentErrorCode.UnsupportedProvider, result.Error);
    }

    [Fact]
    public void Initialize_EdhrecKnowledgeSource_Rejects() =>
        Assert.Equal(AgentErrorCode.UnsupportedProvider, Init(Request() with
        {
            KnowledgeSource = AgentProvider.Edhrec,
            Providers =
            [
                new AgentProviderPermission
                {
                    Provider = AgentProvider.Edhrec,
                    AllowedData = [AgentProviderData.CommanderName]
                }
            ]
        }).Error);

    private static void AssertInvalidBoards(IReadOnlyList<Guid> canonicalIds, params AgentCandidateBoard[] boards) =>
        Assert.Equal(AgentErrorCode.InvalidRunInput, Init(Request() with
        {
            CanonicalCardIds = canonicalIds,
            CandidateBoards = boards
        }).Error);

    private static AgentCandidateBoard Board(AgentCandidateBoardKind kind, params Guid[] cards) =>
        new() { Kind = kind, CardIds = cards };

    private static AgentRunInitRequest Request() => new()
    {
        Initiator = AgentAuthority.User,
        Mode = AgentMode.Trim,
        InitialDeckHash = "initial-hash",
        InitialDeck = [Entry(Card, 2), Entry(AgentRunContractTests.Commander, 1, AgentZone.CommandZone)],
        Commanders = [new AgentCommanderSlot { CardId = AgentRunContractTests.Commander, Slot = 1 }],
        BudgetFilePath = "user-budget.json"
    };

    private static AgentCardQuantity Entry(Guid id, int quantity, AgentZone zone = AgentZone.MainDeck) =>
        new() { CardId = id, Quantity = quantity, Zone = zone };

    /// <summary>Omits the ruleset ID when serializing a legacy run spec.</summary>
    [Fact]
    public void Serialize_RunSpecWithNullRulesetId_OmitsRulesetId()
    {
        var spec = Assert.IsType<AgentRunSpec>(Init(Request()).Spec);
        var legacy = spec with { ToolSettings = spec.ToolSettings with { CommanderRulesetId = null } };
        var json = JsonSerializer.SerializeToElement(legacy, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.False(json.GetProperty("toolSettings").TryGetProperty("commanderRulesetId", out _));
    }

    private static AgentRunInitResult Init(AgentRunInitRequest request) =>
        AgentRunInitializer.Initialize(request, new BudgetFiles(new AgentUserBudgetFile { Limits = Budget, ContentHash = "budget-hash" }), Started,
            () => CommanderRuleset.LoadEmbedded().RulesetId);

    private sealed class BudgetFiles(AgentUserBudgetFile? file) : IAgentUserBudgetFiles
    {
        public AgentUserBudgetFile? Read(string path) => file;
    }
}
