using DeckFlow.Core.CutLab;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Models;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class CutLabViewModelWordingTests
{
    [Theory]
    [InlineData("Command Tower", "Command Tower")]
    [InlineData("Command Tower · MV 0", "Command Tower")]
    [InlineData("command tower · MV 0", "Command Tower")]
    [InlineData("Command Tower · MV 2.5", "Command Tower")]
    [InlineData("Command Tower · MV 2.25", "Command Tower")]
    public void FindLockableEvidenceCard_MatchesSupportedCardLabels(string evidence, string expected)
    {
        var model = new CutLabViewModel
        {
            Pool =
            [
                new CutLabPoolCard { Name = "Commander", IsCommander = true, IsLocked = true },
                new CutLabPoolCard { Name = "Command Tower" },
            ],
        };

        CutLabPoolCard? match = model.FindLockableEvidenceCard(evidence);

        Assert.NotNull(match);
        Assert.Equal(expected, match.Name);
    }

    [Theory]
    [InlineData("2 cards above the floor")]
    [InlineData("Command")]
    [InlineData("Commander")]
    [InlineData("Command Tower · MV ")]
    [InlineData("Command Tower · MV unknown")]
    [InlineData("Command Tower · MV 2 extra")]
    [InlineData("Command Tower · MV 2.123")]
    public void FindLockableEvidenceCard_LeavesNonCardAndCommanderEvidenceInert(string evidence)
    {
        var model = new CutLabViewModel
        {
            Pool =
            [
                new CutLabPoolCard { Name = "Commander", IsCommander = true, IsLocked = true },
                new CutLabPoolCard { Name = "Command Tower" },
            ],
        };

        Assert.Null(model.FindLockableEvidenceCard(evidence));
    }

    [Theory]
    [InlineData("Kommand Tower", "kommand tower")]
    [InlineData("ſong", "song")]
    [InlineData("Ωmega", "ωmega")]
    public void FindLockableEvidenceCard_DoesNotApplyUnicodeCaseFolding(string evidence, string cardName)
    {
        var model = new CutLabViewModel
        {
            Pool =
            [
                new CutLabPoolCard { Name = cardName },
            ],
        };

        Assert.Null(model.FindLockableEvidenceCard(evidence));
    }

    [Theory]
    [InlineData("Counterspell", "Counterspell")]
    [InlineData("Counterspell · MV 2", "Counterspell")]
    public void FindLockableEvidenceCard_MatchesLockableNonCommanderCardAndManaValueLabels(string evidence, string expected)
    {
        var model = new CutLabViewModel
        {
            Pool =
            [
                new CutLabPoolCard { Name = "The Ur-Dragon", IsCommander = true, IsLocked = true },
                new CutLabPoolCard { Name = "Counterspell" },
                new CutLabPoolCard { Name = "Command Tower" },
            ],
        };

        CutLabPoolCard? match = model.FindLockableEvidenceCard(evidence);

        Assert.NotNull(match);
        Assert.Equal(expected, match.Name);
    }

    [Theory]
    [InlineData("The Ur-Dragon")]
    [InlineData("Mana Drain")]
    public void FindLockableEvidenceCard_ReturnsNullForCommanderOnlyAndMissingCardMatches(string evidence)
    {
        var model = new CutLabViewModel
        {
            Pool =
            [
                new CutLabPoolCard { Name = "The Ur-Dragon", IsCommander = true, IsLocked = true },
                new CutLabPoolCard { Name = "Counterspell" },
                new CutLabPoolCard { Name = "Command Tower" },
            ],
        };

        Assert.Null(model.FindLockableEvidenceCard(evidence));
    }

    [Theory]
    [InlineData(0, "0 cards")]
    [InlineData(1, "1 card")]
    [InlineData(2, "2 cards")]
    public void FormatCutsMadeCount_ReturnsExpectedCardWording(int count, string expected)
    {
        Assert.Equal(expected, CutLabViewModel.FormatCutsMadeCount(count));
    }

    [Theory]
    [InlineData(0, "0 cuts so far")]
    [InlineData(1, "1 cut so far")]
    [InlineData(2, "2 cuts so far")]
    public void FormatCutsAcceptedSoFar_ReturnsExpectedCutWording(int count, string expected)
    {
        Assert.Equal(expected, CutLabViewModel.FormatCutsAcceptedSoFar(count));
    }

    [Fact]
    public void ComposeProposalGlance_WithMeaningfulDeltas_BuildsMovedDeckNumberCountAndTwoLargestMoves()
    {
        string actual = CutLabViewModel.ComposeProposalGlance(new CutLabProposalDeltas
        {
            ChangedFamilyCount = 3,
            Deltas =
            [
                new CutLabMetricDelta { Label = "Ramp", Delta = -1, Unit = CutLabMetricUnit.Cards, IsMeaningful = true },
                new CutLabMetricDelta { Label = "Turn-3 odds", Delta = -2, Unit = CutLabMetricUnit.Percent, IsMeaningful = true },
                new CutLabMetricDelta { Label = "Flood risk", Delta = 1, Unit = CutLabMetricUnit.Percent, IsMeaningful = true },
            ],
        }, "Metrics are unavailable.");

        Assert.Equal("3 of 7 deck numbers move · Turn-3 odds −2pt · Ramp −1", actual);
    }

    [Fact]
    public void ComposeProposalGlance_KeepableAndScrewMirror_ShowsKeepableNotScrew()
    {
        string actual = CutLabViewModel.ComposeProposalGlance(new CutLabProposalDeltas
        {
            ChangedFamilyCount = 2,
            Deltas =
            [
                new CutLabMetricDelta { Kind = CutLabMetricKind.KeepableHand, Label = "Keepable", Delta = -8, Unit = CutLabMetricUnit.Percent, IsMeaningful = true },
                new CutLabMetricDelta { Kind = CutLabMetricKind.Screw, Label = "Screw", Delta = 8, Unit = CutLabMetricUnit.Percent, IsMeaningful = true },
                new CutLabMetricDelta { Kind = CutLabMetricKind.CommanderOnTime, Label = "Commander", Delta = -4, Unit = CutLabMetricUnit.Percent, IsMeaningful = true },
            ],
        }, "Metrics are unavailable.");

        Assert.Contains("Keepable −8pt", actual);
        Assert.Contains("Commander −4pt", actual);
        Assert.DoesNotContain("Screw", actual);
    }

    [Fact]
    public void ComposeProposalGlance_WithoutDeltas_ReturnsDeltaUnavailableMessage()
    {
        Assert.Equal("Metrics are unavailable.", CutLabViewModel.ComposeProposalGlance(null, "Metrics are unavailable."));
    }

    [Fact]
    public void From_BuildsIntakeSummaryFromResolvedCommanderAndDeclaredIntent()
    {
        var request = new CutLabRequest
        {
            Bracket = 4,
            PlayExperience = "Focused",
        };
        var result = new CutLabProcessResult
        {
            HasResult = true,
            BoardCounts = new BoardCounts
            {
                MainboardCount = 99,
                SideboardCount = 2,
                MaybeboardCount = 1,
            },
            State = new CutLabState
            {
                Commander = "Zur the Enchanter",
                Pool =
                [
                    new CutLabPoolCard { Name = "Zur the Enchanter", Quantity = 1, IsCommander = true },
                    new CutLabPoolCard { Name = "Island", Quantity = 101 },
                ],
            },
        };

        CutLabViewModel model = CutLabViewModel.From(request, result);

        Assert.Equal(
            "Zur the Enchanter · 102 cards · B4 High-Power · Focused · Main 99 · Sideboard 2 · Considering/Maybe 1",
            model.IntakeSummaryText);
    }

    [Theory]
    [InlineData(1, "B1 Exhibition")]
    [InlineData(null, "Bracket not set")]
    public void IntakeSummary_BracketOne_UsesExhibitionLabel(int? bracket, string expected)
    {
        var request = new CutLabRequest { Bracket = bracket };
        var result = new CutLabProcessResult { HasResult = true };

        CutLabViewModel model = CutLabViewModel.From(request, result);

        Assert.Contains(expected, model.IntakeSummaryText);
    }

    [Fact]
    public void From_BuildsThreeGoalRowsInFixedOrderWithDynamicLabels()
    {
        var request = new CutLabRequest
        {
            PlayExperience = "Focused",
        };
        var result = new CutLabProcessResult
        {
            State = new CutLabState
            {
                Goals = new CutLabGoalSettings
                {
                    CommanderByTurn = 5,
                    EngineByTurn = 4,
                    RepresentativeLineByTurn = 7,
                },
                BaselineSnapshot = BuildSnapshot(42.1, 65.4, 51.6),
            },
            CurrentSnapshot = BuildSnapshot(57.4, 71.2, 62.8),
        };

        CutLabViewModel model = CutLabViewModel.From(request, result);

        Assert.Collection(
            model.GoalRows,
            row =>
            {
                Assert.Equal(CutLabMetricKind.CommanderByTurn, row.Kind);
                Assert.Equal("commander", row.GoalKey);
                Assert.Equal("GoalCommanderByTurn", row.FieldName);
                Assert.Equal("Commander by turn 5", row.Label);
                Assert.Equal(5, row.TurnValue);
            },
            row =>
            {
                Assert.Equal(CutLabMetricKind.EngineByTurn, row.Kind);
                Assert.Equal("engine", row.GoalKey);
                Assert.Equal("GoalEngineByTurn", row.FieldName);
                Assert.Equal("Engine by turn 4", row.Label);
                Assert.Equal(4, row.TurnValue);
            },
            row =>
            {
                Assert.Equal(CutLabMetricKind.RepresentativeLineByTurn, row.Kind);
                Assert.Equal("representative-line", row.GoalKey);
                Assert.Equal("GoalPlanByTurn", row.FieldName);
                Assert.Equal("Representative line by turn 7", row.Label);
                Assert.Equal(7, row.TurnValue);
            });
    }

    [Theory]
    [InlineData(3, "")]
    [InlineData(5, "2.0%")]
    public void From_OnlyComparesGoalBaselineAtTheSameTurn(int baselineTurn, string expectedBaseline)
    {
        var result = new CutLabProcessResult
        {
            State = new CutLabState
            {
                Goals = new CutLabGoalSettings { CommanderByTurn = 5 },
                BaselineSnapshot = new CutLabMetricSnapshot
                {
                    Metrics = [BuildMetric(CutLabMetricKind.CommanderByTurn, $"Commander by turn {baselineTurn}", 2)],
                },
            },
            CurrentSnapshot = new CutLabMetricSnapshot
            {
                Metrics = [BuildMetric(CutLabMetricKind.CommanderByTurn, "Commander by turn 5", 35)],
            },
        };

        CutLabViewModel model = CutLabViewModel.From(new CutLabRequest(), result);

        CutLabGoalRowView row = Assert.Single(model.GoalRows, row => row.Kind == CutLabMetricKind.CommanderByTurn);
        Assert.Equal("35.0%", row.CurrentProbability);
        Assert.Equal(expectedBaseline, row.BaselineProbability);
        Assert.Equal(baselineTurn == 5, row.DeltaValueToken.Length > 0);
    }

    [Fact]
    public void From_FlagsRepresentativeLineGoalAsUncappedForCasualPlayOnly()
    {
        var casualRequest = new CutLabRequest
        {
            PlayExperience = "Casual",
        };
        var casualResult = new CutLabProcessResult
        {
            State = new CutLabState
            {
                Goals = new CutLabGoalSettings(),
                BaselineSnapshot = BuildSnapshot(40, 50, 60),
            },
            CurrentSnapshot = BuildSnapshot(41, 51, 61),
        };

        CutLabViewModel casualModel = CutLabViewModel.From(casualRequest, casualResult);

        Assert.False(casualModel.GoalRows[0].IsUncappedInCasual);
        Assert.False(casualModel.GoalRows[1].IsUncappedInCasual);
        Assert.True(casualModel.GoalRows[2].IsUncappedInCasual);

        var cedhRequest = new CutLabRequest
        {
            PlayExperience = "cEDH",
        };

        CutLabViewModel cedhModel = CutLabViewModel.From(cedhRequest, casualResult);

        Assert.All(cedhModel.GoalRows, row => Assert.False(row.IsUncappedInCasual));
    }

    [Fact]
    public void From_BuildsWorkingListRowsFromDerivedListAndFiltersAddableBasics()
    {
        var request = new CutLabRequest
        {
            PlayExperience = "Focused",
        };
        var result = new CutLabProcessResult
        {
            HasResult = true,
            State = new CutLabState
            {
                Pool =
                [
                    new CutLabPoolCard
                    {
                        Name = "Commander",
                        Quantity = 1,
                        TypeLine = "Legendary Creature",
                        IsCommander = true,
                        IsLocked = true,
                    },
                    new CutLabPoolCard
                    {
                        Name = "Island",
                        Quantity = 3,
                        TypeLine = "Basic Land — Island",
                    },
                    new CutLabPoolCard
                    {
                        Name = "Relentless Rats",
                        Quantity = 2,
                        TypeLine = "Creature — Rat",
                    },
                    new CutLabPoolCard
                    {
                        Name = "Sol Ring",
                        Quantity = 1,
                        TypeLine = "Artifact",
                    },
                ],
                Decisions =
                [
                    new CutLabDecision
                    {
                        CardName = "Sol Ring",
                        Kind = CutLabDecisionKind.Accepted,
                        Round = "round-1",
                        Ordinal = 1,
                    },
                ],
                QuantityAdjustments =
                [
                    new CutLabQuantityAdjustment
                    {
                        Name = "Island",
                        Delta = 2,
                    },
                    new CutLabQuantityAdjustment
                    {
                        Name = "Forest",
                        Delta = 1,
                        IsAddedBasic = true,
                    },
                ],
            },
            RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["Commander"] = [],
                ["Island"] = ["lands"],
                ["Relentless Rats"] = ["engines"],
                ["Forest"] = ["lands"],
                ["Sol Ring"] = ["ramp"],
            },
        };

        CutLabViewModel model = CutLabViewModel.From(request, result);

        CutLabTunableRowView island = Assert.Single(model.WorkingListRows, row => row.Name == "Island");
        Assert.Equal(5, island.CurrentQuantity);
        Assert.True(island.IsLegalMultiple);
        Assert.Equal(CutLabLegality.LegalMax("Island"), island.LegalMax);
        Assert.False(island.IsAddedBasic);

        CutLabTunableRowView forest = Assert.Single(model.WorkingListRows, row => row.Name == "Forest");
        Assert.Equal(1, forest.CurrentQuantity);
        Assert.True(forest.IsAddedBasic);
        Assert.Equal("Lands", forest.RoleLabel);

        CutLabTunableRowView rats = Assert.Single(model.WorkingListRows, row => row.Name == "Relentless Rats");
        Assert.Equal(2, rats.CurrentQuantity);
        Assert.True(rats.IsLegalMultiple);
        Assert.Equal(CutLabLegality.LegalMax("Relentless Rats"), rats.LegalMax);
        Assert.False(rats.IsLocked);

        Assert.DoesNotContain(model.WorkingListRows, row => row.Name == "Sol Ring");
        Assert.DoesNotContain(model.AddableBasics, name => string.Equals(name, "Island", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(model.AddableBasics, name => string.Equals(name, "Forest", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("Wastes", model.AddableBasics);
        string[] addableBasics = model.AddableBasics.ToArray();
        Assert.True(Array.IndexOf(addableBasics, "Plains") < Array.IndexOf(addableBasics, "Wastes"));
    }

    [Fact]
    public void From_BuildsWorkingListRowsWithLockStateForLockedLegalMultiples()
    {
        var request = new CutLabRequest
        {
            PlayExperience = "Focused",
        };
        var result = new CutLabProcessResult
        {
            HasResult = true,
            State = new CutLabState
            {
                Pool =
                [
                    new CutLabPoolCard
                    {
                        Name = "Commander",
                        Quantity = 1,
                        TypeLine = "Legendary Creature",
                        IsCommander = true,
                        IsLocked = true,
                    },
                    new CutLabPoolCard
                    {
                        Name = "Relentless Rats",
                        Quantity = 2,
                        TypeLine = "Creature — Rat",
                        IsLocked = true,
                    },
                ],
            },
            RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["Commander"] = [],
                ["Relentless Rats"] = ["engines"],
            },
        };

        CutLabViewModel model = CutLabViewModel.From(request, result);

        CutLabTunableRowView rats = Assert.Single(model.WorkingListRows, row => row.Name == "Relentless Rats");
        Assert.Equal(2, rats.CurrentQuantity);
        Assert.True(rats.IsLegalMultiple);
        Assert.True(rats.LegalMax > rats.CurrentQuantity);
        Assert.True(rats.IsLocked);
    }

    [Fact]
    public void From_UsesDerivedWorkingListForCurrentCount()
    {
        var request = new CutLabRequest
        {
            PlayExperience = "Focused",
        };
        var result = new CutLabProcessResult
        {
            HasResult = true,
            State = new CutLabState
            {
                Pool =
                [
                    new CutLabPoolCard
                    {
                        Name = "Commander",
                        Quantity = 1,
                        TypeLine = "Legendary Creature",
                        IsCommander = true,
                        IsLocked = true,
                    },
                    new CutLabPoolCard
                    {
                        Name = "Island",
                        Quantity = 38,
                        TypeLine = "Basic Land — Island",
                    },
                ],
                QuantityAdjustments =
                [
                    new CutLabQuantityAdjustment
                    {
                        Name = "Island",
                        Delta = 2,
                    },
                ],
            },
            RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["Commander"] = [],
                ["Island"] = ["lands"],
            },
        };

        CutLabViewModel model = CutLabViewModel.From(request, result);

        Assert.Equal(41, model.CurrentCount);
        Assert.Equal(40, Assert.Single(model.WorkingListRows, row => row.Name == "Island").CurrentQuantity);
    }

    [Fact]
    public void From_PopulatesStickyBarLockedAndCurrentCounts()
    {
        var request = new CutLabRequest
        {
            PlayExperience = "Focused",
        };
        var result = new CutLabProcessResult
        {
            HasResult = true,
            State = new CutLabState
            {
                Pool =
                [
                    new CutLabPoolCard
                    {
                        Name = "Commander",
                        Quantity = 1,
                        TypeLine = "Legendary Creature",
                        IsCommander = true,
                        IsLocked = true,
                    },
                    new CutLabPoolCard
                    {
                        Name = "Island",
                        Quantity = 38,
                        TypeLine = "Basic Land - Island",
                    },
                    new CutLabPoolCard
                    {
                        Name = "Mana Crypt",
                        Quantity = 1,
                        TypeLine = "Artifact",
                        IsLocked = true,
                    },
                ],
                QuantityAdjustments =
                [
                    new CutLabQuantityAdjustment
                    {
                        Name = "Island",
                        Delta = 2,
                    },
                ],
            },
        };

        CutLabViewModel model = CutLabViewModel.From(request, result);

        Assert.Equal(2, model.StickyBar.LockedCount);
        Assert.Equal(42, model.StickyBar.CurrentCount);
    }

    [Fact]
    public void From_BuildsPoolStatusTextFromCommanderInclusiveBaselineCount()
    {
        var request = new CutLabRequest
        {
            PlayExperience = "Focused",
        };
        var result = new CutLabProcessResult
        {
            HasResult = true,
            State = new CutLabState
            {
                Pool =
                [
                    new CutLabPoolCard
                    {
                        Name = "Commander",
                        Quantity = 1,
                        TypeLine = "Legendary Creature",
                        IsCommander = true,
                        IsLocked = true,
                    },
                    new CutLabPoolCard
                    {
                        Name = "Island",
                        Quantity = 148,
                        TypeLine = "Basic Land — Island",
                    },
                    new CutLabPoolCard
                    {
                        Name = "Mana Crypt",
                        Quantity = 1,
                        TypeLine = "Artifact",
                        IsLocked = true,
                    },
                ],
            },
            RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["Commander"] = [],
                ["Island"] = ["lands"],
                ["Mana Crypt"] = ["ramp"],
            },
        };

        CutLabViewModel model = CutLabViewModel.From(request, result);

        Assert.Equal(150, model.BaselineCount);
        Assert.Equal($"{model.BaselineCount} cards in pool · 2 locked", model.PoolStatusText);
    }

    [Fact]
    public void From_MergesComboProtectedFindingsIntoOneGroup()
    {
        var request = new CutLabRequest
        {
            PlayExperience = "Focused",
        };
        var result = new CutLabProcessResult
        {
            Findings = new CutLabStructuralFindingsResult(
                [
                    new(
                        CutLabFindingKind.ComboProtected,
                        "Combo-protected cards",
                        "Card A is a Combo piece card for Infinite mana. Cutting this in round 1 is inadvisable.",
                        [new CutLabFindingEvidence("Card A", 2, ComboBadgeState.CompletePiece)]),
                    new(
                        CutLabFindingKind.ComboProtected,
                        "Combo-protected cards",
                        "Card B is a combo option: add Missing Piece for Infinite mana.",
                        [new CutLabFindingEvidence("Card B", 3, ComboBadgeState.NeedsPartner)]),
                    new(
                        CutLabFindingKind.WeakFloorCase,
                        "Weak floor cases",
                        "Ramp is at 1 against a floor of 1 — every card in this role is effectively protected already.",
                        [new CutLabFindingEvidence("Arcane Signet", null)]),
                ],
                ComboDataAvailable: true,
                CategoryDataAvailable: true),
        };

        CutLabViewModel model = CutLabViewModel.From(request, result);

        CutLabFindingGroupView comboGroup = Assert.Single(
            model.FindingGroups,
            group => group.Kind == CutLabFindingKind.ComboProtected);
        Assert.Equal("Combo-protected cards", comboGroup.Heading);
        Assert.Equal(2, comboGroup.Items.Count);
    }

    [Fact]
    public void From_AssignsComboBadgeMapForInitialRender()
    {
        var request = new CutLabRequest
        {
            PlayExperience = "Focused",
        };
        Dictionary<string, CutLabComboBadgeView> comboBadgeByCardName = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Heliod, Sun-Crowned"] = new CutLabComboBadgeView
            {
                BadgeState = ComboBadgeState.CompletePiece,
                Context = "Infinite damage",
            },
            ["Walking Ballista"] = new CutLabComboBadgeView
            {
                BadgeState = ComboBadgeState.NeedsPartner,
                Context = "Combo option: add Heliod, Sun-Crowned",
            },
        };
        var result = new CutLabProcessResult
        {
            ComboBadgeByCardName = comboBadgeByCardName,
        };

        CutLabViewModel model = CutLabViewModel.From(request, result);

        Assert.Same(comboBadgeByCardName, model.ComboBadgeByCardName);
        Assert.Equal(ComboBadgeState.CompletePiece, model.ComboBadgeByCardName["Heliod, Sun-Crowned"].BadgeState);
        Assert.Equal("Infinite damage", model.ComboBadgeByCardName["Heliod, Sun-Crowned"].Context);
        Assert.Equal(ComboBadgeState.NeedsPartner, model.ComboBadgeByCardName["Walking Ballista"].BadgeState);
        Assert.Equal("Combo option: add Heliod, Sun-Crowned", model.ComboBadgeByCardName["Walking Ballista"].Context);
    }

    private static CutLabMetricSnapshot BuildSnapshot(double commander, double engine, double representativeLine)
        => new()
        {
            Metrics =
            [
                BuildMetric(CutLabMetricKind.CommanderByTurn, "Commander by turn", commander),
                BuildMetric(CutLabMetricKind.EngineByTurn, "Engine by turn", engine),
                BuildMetric(CutLabMetricKind.RepresentativeLineByTurn, "Representative line by turn", representativeLine),
            ],
        };

    private static CutLabMetricValue BuildMetric(CutLabMetricKind kind, string label, double value)
        => new()
        {
            Kind = kind,
            Family = CutLabMetricFamily.CategoryByTurn,
            Label = label,
            Value = value,
            Unit = CutLabMetricUnit.Percent,
        };
}
