using DeckFlow.Core.CutLab;
using DeckFlow.Web.Models;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Coverage for direct Cut Lab floor-row view-model projection.</summary>
public sealed class CutLabViewModelTests
{
    [Theory]
    [InlineData(0, 0, 0, "Lands: 0/0 (0%) as your pool stands now (0 cards).")]
    [InlineData(1, 8, 1, "Lands: 1/8 (13%) as your pool stands now (1 card).")]
    [InlineData(0, 8, 1, "Lands: 0/8 (0%) as your pool stands now (1 card).")]
    [InlineData(19, 32.5, 86, "Lands: 19/32 (58%) as your pool stands now (86 cards).")]
    public void FormatLandsSummary_VaryingLandCounts_FormatsCountTargetPercentageAndPoolSize(
        int actualLands, double targetLands, int currentCount, string expected)
    {
        Assert.Equal(expected, CutLabViewModel.FormatLandsSummary(actualLands, targetLands, currentCount));
    }

    [Theory]
    [InlineData("", false, false)]
    [InlineData("", true, true)]
    [InlineData("stax", false, true)]
    public void IsStepComplete_Plan_RequiresAnArchetypeOrNonCommanderLock(
        string archetype, bool userLocked, bool expected)
    {
        var model = new CutLabViewModel
        {
            PlanPanel = new CutLabPlanPanelView
            {
                ArchetypeRows = [new CutLabPlanArchetypeRowView { Slug = archetype, IsChecked = true }],
            },
            Pool =
            [
                new CutLabPoolCard { Name = "Commander", IsCommander = true, IsLocked = true },
                new CutLabPoolCard { Name = "Sol Ring", IsLocked = userLocked },
            ],
        };

        Assert.Equal(expected, model.IsStepComplete(CutLabSteps.Plan));
    }

    [Theory]
    [InlineData(103, 3, false)]
    [InlineData(100, 0, true)]
    [InlineData(99, 0, true)]
    public void IsStepComplete_Cut_UsesRemainingCuts(int currentCount, int remaining, bool expected)
    {
        var model = new CutLabViewModel
        {
            CurrentCount = currentCount,
            StickyBar = new CutLabStickyBarView { CardsRemainingToCut = remaining },
        };

        Assert.Equal(expected, model.IsStepComplete(CutLabSteps.Decide));
    }

    [Theory]
    [InlineData(99, 0)]
    [InlineData(103, null)]
    public void From_NoRemainingCuts_CompletesCut(int currentCount, int? remaining)
    {
        var state = new CutLabState
        {
            Pool = [new() { Name = "Island", Quantity = currentCount }],
        };
        var result = new CutLabProcessResult
        {
            State = state,
            RoundPlan = remaining is int count
                ? new CutLabRoundPlan { Queue = [], CardsRemainingToTarget = count }
                : null,
        };

        var model = CutLabViewModel.From(new CutLabRequest(), result);

        Assert.Equal(currentCount, model.CurrentCount);
        Assert.Equal(0, model.StickyBar.CardsRemainingToCut);
        Assert.True(model.IsStepComplete(CutLabSteps.Decide));
    }

    [Theory]
    [InlineData(CutLabSteps.Process, true, false)]
    [InlineData(CutLabSteps.Goals, true, false)]
    [InlineData(CutLabSteps.Export, false, false)]
    [InlineData(CutLabSteps.Export, true, true)]
    public void IsStepComplete_Result_OnlyMarksExportAfterExport(int step, bool hasExport, bool expected)
    {
        var model = new CutLabViewModel
        {
            HasResult = true,
            Export = new CutLabExportView { HasExport = hasExport },
        };

        Assert.Equal(expected, model.IsStepComplete(step));
    }

    [Fact]
    public void BuildPlanPanel_CheckedThemeBelowSample_SetsThinThemeDataNote()
    {
        CutLabCommanderTheme first = new() { Slug = "first", DeckCount = 2 };
        CutLabCommanderTheme second = new() { Slug = "second", DeckCount = 5 };
        CutLabPlanProfile profile = new() { CommanderThemes = [first, second] };

        CutLabPlanPanelView panel = CutLabViewModel.BuildPlanPanel(profile, [first, second], false);

        Assert.Equal("Theme data too thin (2 decks) — using structural cuts.", panel.ThinThemeDataNote);
    }

    [Fact]
    public void BuildPlanPanel_CheckedThemesAtSample_NoNote()
    {
        CutLabCommanderTheme first = new() { Slug = "first", DeckCount = 20 };
        CutLabCommanderTheme second = new() { Slug = "second", DeckCount = 25 };
        CutLabPlanProfile profile = new() { CommanderThemes = [first, second] };

        CutLabPlanPanelView panel = CutLabViewModel.BuildPlanPanel(profile, [first, second], false);

        Assert.Null(panel.ThinThemeDataNote);
    }

    [Fact]
    public void BuildPlanPanel_ThinThemeNotChecked_NoNote()
    {
        CutLabCommanderTheme first = new() { Slug = "first", DeckCount = 2 };
        CutLabCommanderTheme second = new() { Slug = "second", DeckCount = 20 };
        CutLabPlanProfile profile = new() { CommanderThemes = [second] };

        CutLabPlanPanelView panel = CutLabViewModel.BuildPlanPanel(profile, [first, second], false);

        Assert.Null(panel.ThinThemeDataNote);
    }

    [Fact]
    public void BuildPlanPanel_ThemesUnavailable_NoNote()
    {
        CutLabCommanderTheme first = new() { Slug = "first", DeckCount = 2 };
        CutLabCommanderTheme second = new() { Slug = "second", DeckCount = 5 };
        CutLabPlanProfile profile = new() { CommanderThemes = [first, second] };

        CutLabPlanPanelView panel = CutLabViewModel.BuildPlanPanel(profile, [first, second], true);

        Assert.Null(panel.ThinThemeDataNote);
    }

    [Fact]
    public void From_UnsortedPool_SortsAllDisplayListsWithCommanderPinnedOnlyInLockPool()
    {
        CutLabPoolCard[] pool =
        [
            new() { Name = "zebra", TypeLine = "Creature — Wizard" },
            new() { Name = "alpha", TypeLine = "Creature — Wizard" },
            new() { Name = "Zulu Commander", TypeLine = "Creature — Wizard", IsCommander = true },
            new() { Name = "Alpha", TypeLine = "Creature — Wizard" },
            new() { Name = "A // Z", TypeLine = "Creature — Wizard" },
            new() { Name = "Beta Commander", TypeLine = "Creature — Wizard", IsCommander = true },
        ];
        var model = CutLabViewModel.From(new CutLabRequest(), new CutLabProcessResult
        {
            State = new CutLabState { Pool = pool },
            RoleAssignmentsByCardName = pool.ToDictionary(card => card.Name,
                _ => (IReadOnlyList<string>)["draw"], StringComparer.Ordinal),
        });

        string[] alphabetical = ["A // Z", "Alpha", "alpha", "Beta Commander", "zebra", "Zulu Commander"];
        Assert.Equal(["Beta Commander", "Zulu Commander", "A // Z", "Alpha", "alpha", "zebra"],
            model.PoolRows.Select(row => row.Card.Name));
        Assert.Equal(alphabetical, model.PoolRows.OrderBy(row => row.AlphabeticalIndex).Select(row => row.Card.Name));
        Assert.Equal(alphabetical, Assert.Single(model.TypeGroups).Members.Select(card => card.Name));
        Assert.Equal(alphabetical, model.RoleGroups.Single(group => group.RoleKey == "draw").Members.Select(card => card.Name));
    }

    [Fact]
    public void From_UnsortedPool_PreservesStatePoolOrderAndReferences()
    {
        CutLabPoolCard[] pool = [new() { Name = "Zulu" }, new() { Name = "Alpha" }];
        var state = new CutLabState { Pool = pool };
        var model = CutLabViewModel.From(new CutLabRequest(), new CutLabProcessResult { State = state });

        Assert.Same(pool, state.Pool);
        Assert.Same(pool, model.Pool);
        Assert.Equal(["Zulu", "Alpha"], state.Pool.Select(card => card.Name));
        Assert.Equal([1, 0], model.PoolRows.Select(row => row.PoolIndex));
    }

    [Fact]
    public void From_LockedMultiRoleCardAndCommander_CountsQuantityForEveryRole()
    {
        var result = new CutLabProcessResult
        {
            HasResult = true,
            State = new CutLabState
            {
                Pool =
                [
                    new CutLabPoolCard { Name = "Dual", Quantity = 2, IsLocked = true },
                    new CutLabPoolCard { Name = "Commander", Quantity = 1, IsCommander = true },
                    new CutLabPoolCard { Name = "Unlocked", Quantity = 4 },
                ],
            },
            RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>>
            {
                ["Dual"] = ["ramp", "engines"],
                ["Commander"] = ["engines"],
                ["Unlocked"] = ["ramp"],
            },
            ResolvedFloors =
            [
                CreateResolvedFloor("ramp", 1, null, 1, 1),
                CreateResolvedFloor("engines", 1, null, 1, 1),
                CreateResolvedFloor("lands", 1, null, 1, 1),
            ],
        };

        var model = CutLabViewModel.From(new CutLabRequest(), result);

        Assert.Equal(new[] { 2, 3, 0 }, model.FloorRows.Select(row => row.LockedCount).ToArray());
    }

    [Fact]
    public void From_InfrastructureProposal_RendersInfrastructureRoundCopy()
    {
        var result = new CutLabProcessResult
        {
            HasResult = true,
            State = new CutLabState
            {
                Pool =
                [
                    new CutLabPoolCard { Name = "Sol Ring", Quantity = 1 },
                ],
            },
            RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase),
            Findings = new CutLabStructuralFindingsResult([], true, true),
            RoundPlan = new CutLabRoundPlan
            {
                CardsRemainingToTarget = 1,
                Queue =
                [
                    new CutLabRoundQueueItem(
                        "Sol Ring",
                        CutLabCutRoundEngine.InfrastructureKey,
                        CutLabCutRoundEngine.InfrastructureLabel,
                        1,
                        []),
                ],
                NextProposal = new CutLabRoundQueueItem(
                    "Sol Ring",
                    CutLabCutRoundEngine.InfrastructureKey,
                    CutLabCutRoundEngine.InfrastructureLabel,
                    1,
                    []),
            },
        };

        CutLabViewModel model = CutLabViewModel.From(new CutLabRequest(), result);

        Assert.Equal(CutLabCutRoundEngine.InfrastructureKey, model.Proposal.RoundKey);
        Assert.Equal(CutLabCutRoundEngine.InfrastructureLabel, model.Proposal.RoundLabel);
        Assert.Equal("Mana base & staples — proposed only after everything else.", model.Proposal.RoundBannerBody);
    }

    [Fact]
    public void From_CutsMade_UsesStoredThemeAvailabilityOverCurrentPlan()
    {
        var result = new CutLabProcessResult
        {
            State = new CutLabState
            {
                Pool =
                [
                    new CutLabPoolCard { Name = "Kept Card" },
                    new CutLabPoolCard { Name = "Deferred Card" },
                    new CutLabPoolCard { Name = "Locked Card", IsLocked = true },
                ],
                Decisions =
                [
                    new CutLabDecision
                    {
                        CardName = "Arcane Signet",
                        Kind = CutLabDecisionKind.Accepted,
                        Round = CutLabCutRoundEngine.Round1Key,
                        CheckedCommanderThemesAvailable = true,
                        Ordinal = 1,
                    },
                    new CutLabDecision { CardName = "Kept Card", Kind = CutLabDecisionKind.Rejected, Round = CutLabCutRoundEngine.Round1Key, Ordinal = 4 },
                    new CutLabDecision { CardName = "Deferred Card", Kind = CutLabDecisionKind.Deferred, Round = CutLabCutRoundEngine.Round2Key, Ordinal = 3 },
                    new CutLabDecision { CardName = "Locked Card", Kind = CutLabDecisionKind.Rejected, Round = CutLabCutRoundEngine.Round1Key, Ordinal = 5 },
                ],
            },
            RoundPlan = new CutLabRoundPlan { Queue = [], CardsRemainingToTarget = 1, CheckedCommanderThemesAvailable = false },
        };

        CutLabViewModel model = CutLabViewModel.From(new CutLabRequest(), result);

        Assert.Equal(CutLabCutRoundEngine.Round1Label, Assert.Single(model.CutsMade).RoundLabel);
        Assert.Equal(typeof(IReadOnlyList<CutLabCutMadeRowView>), typeof(CutLabViewModel).GetProperty("Kept")?.PropertyType);
        Assert.Equal(typeof(IReadOnlyList<CutLabCutMadeRowView>), typeof(CutLabViewModel).GetProperty("Deferred")?.PropertyType);
        Assert.Equal("Kept Card", Assert.Single(model.Kept).CardName);
        Assert.Equal("Deferred Card", Assert.Single(model.Deferred).CardName);
    }

    [Fact]
    public void BuildFloorRows_OutOfScopeRole_ShowsNotApplicable()
    {
        IReadOnlyList<CutLabFloorRowView> rows = BuildRows(
        [
            CreateResolvedFloor("lands", bracketValue: 36, commanderValue: 40, defaultValue: 36, floor: 36),
            CreateResolvedFloor("interaction-mass", bracketValue: 3, commanderValue: 9, defaultValue: 3, floor: 3),
            CreateResolvedFloor("protection", bracketValue: 4, commanderValue: 8, defaultValue: 4, floor: 4),
        ]);

        Assert.Collection(
            rows,
            row =>
            {
                Assert.Equal("n/a", row.CommanderDisplay);
                Assert.False(row.SupportsCommanderFloor);
            },
            row =>
            {
                Assert.Equal("n/a", row.CommanderDisplay);
                Assert.False(row.SupportsCommanderFloor);
            },
            row =>
            {
                Assert.Equal("n/a", row.CommanderDisplay);
                Assert.False(row.SupportsCommanderFloor);
            });
    }

    [Fact]
    public void BuildFloorRows_GoRoleWithNoCommanderMatch_ShowsEmptyMarker()
    {
        CutLabFloorRowView row = Assert.Single(BuildRows(
        [
            CreateResolvedFloor("engines", bracketValue: 6, commanderValue: null, defaultValue: 6, floor: 6),
        ]));

        Assert.True(row.SupportsCommanderFloor);
        Assert.Equal("—", row.CommanderDisplay);
        Assert.NotEqual("n/a", row.CommanderDisplay);
    }

    [Fact]
    public void BuildFloorRows_GoRoleWithCommanderMatch_ShowsTheNumber()
    {
        CutLabFloorRowView row = Assert.Single(BuildRows(
        [
            CreateResolvedFloor("engines", bracketValue: 6, commanderValue: 9, defaultValue: 9, floor: 9),
        ]));

        Assert.Equal("9", row.CommanderDisplay);
    }

    [Fact]
    public void BuildFloorRows_CommanderBelowBracket_StillShowsTheCommanderNumber()
    {
        CutLabFloorRowView row = Assert.Single(BuildRows(
        [
            CreateResolvedFloor("payoffs", bracketValue: 6, commanderValue: 2, defaultValue: 6, floor: 6),
        ]));

        Assert.Equal("2", row.CommanderDisplay);
        Assert.Equal(6, row.Floor);
    }

    [Fact]
    public void BuildFloorRows_SourceLabel_NamesTheDrivingNumber()
    {
        IReadOnlyList<CutLabFloorRowView> rows = BuildRows(
        [
            CreateResolvedFloor("engines", bracketValue: 6, commanderValue: 9, defaultValue: 9, floor: 9),
            CreateResolvedFloor("payoffs", bracketValue: 6, commanderValue: 2, defaultValue: 6, floor: 6),
            CreateResolvedFloor("draw", bracketValue: 8, commanderValue: 8, defaultValue: 8, floor: 8),
            CreateResolvedFloor("wincons", bracketValue: 3, commanderValue: null, defaultValue: 3, floor: 3),
        ]);

        Assert.Equal("Commander", rows[0].SourceLabel);
        Assert.Equal("Bracket", rows[1].SourceLabel);
        Assert.Equal("Bracket", rows[2].SourceLabel);
        Assert.Equal("Bracket", rows[3].SourceLabel);
    }

    [Fact]
    public void BuildFloorRows_SourceDetail_ReportsTheEffectiveDefault()
    {
        IReadOnlyList<CutLabFloorRowView> rows = BuildRows(
        [
            CreateResolvedFloor("engines", bracketValue: 6, commanderValue: 9, defaultValue: 9, floor: 9, resolvedBracket: 4),
            CreateResolvedFloor("payoffs", bracketValue: 6, commanderValue: null, defaultValue: 6, floor: 6, bracketWasFallback: true),
        ]);

        Assert.Equal("Default for B4: 9", rows[0].SourceDetail);
        Assert.Equal("Default: 6 — based on Focused", rows[1].SourceDetail);
    }

    [Theory]
    [InlineData(null, "Casual", "Default: 9 — based on Casual")]
    [InlineData(null, "Focused", "Default: 9 — based on Focused (approximate, old B3 band)")]
    [InlineData(1, "Focused", "Default for B1: 9")]
    [InlineData(2, "Focused", "Default for B2: 9")]
    [InlineData(3, "Focused", "Default for B3 (approximate, old B3 band): 9")]
    [InlineData(4, "Focused", "Default for B4 (approximate, old B4 band): 9")]
    [InlineData(5, "Focused", "Default for B5 (approximate, old B4 band): 9")]
    [InlineData(5, "cEDH", "Default for B5: 11")]
    public void BuildFloorRows_MappedTier_DisplaysDefaultSource(int? tier, string playExperience, string expected)
    {
        var floors = CutLabFloorDefaults.ResolveDefaults(tier, playExperience, 3, [], null, null, null, []);
        var rows = CutLabViewModel.BuildFloorRows(floors, new Dictionary<string, int>(), playExperience);

        Assert.Equal(expected, Assert.Single(rows, row => row.RoleKey == "interaction-targeted").SourceDetail);
    }

    [Fact]
    public void BuildFloorRows_PreservesInPoolAndAtFloorBehavior()
    {
        IReadOnlyList<CutLabFloorRowView> rows = BuildRows(
            [
                CreateResolvedFloor("ramp", bracketValue: 10, commanderValue: 12, defaultValue: 12, floor: 4),
                CreateResolvedFloor("draw", bracketValue: 14, commanderValue: 15, defaultValue: 15, floor: 4),
            ],
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["ramp"] = 5,
                ["draw"] = 6,
            });

        Assert.Equal(5, rows[0].InPoolCount);
        Assert.True(rows[0].AtFloor);
        Assert.Equal(6, rows[1].InPoolCount);
        Assert.False(rows[1].AtFloor);
    }

    [Fact]
    public void BuildFloorRows_EmitsOneRowPerResolvedFloorInOrder()
    {
        IReadOnlyList<CutLabFloorRowView> rows = BuildRows(
        [
            CreateResolvedFloor("wincons", bracketValue: 3, commanderValue: null, defaultValue: 3, floor: 3),
            CreateResolvedFloor("ramp", bracketValue: 10, commanderValue: 12, defaultValue: 12, floor: 12),
            CreateResolvedFloor("lands", bracketValue: 36, commanderValue: null, defaultValue: 36, floor: 36),
        ]);

        Assert.Equal(["wincons", "ramp", "lands"], rows.Select(row => row.RoleKey).ToArray());
    }

    [Fact]
    public void BuildFloorFeasibilityMessage_NamesBothNumbersAndTheRelaxCandidates()
    {
        string message = CutLabViewModel.BuildFloorFeasibilityMessage(new CutLabFloorFeasibilityResult
        {
            RequiredNonlandSlots = 68,
            AvailableNonlandSlots = 63,
            LandsFloor = 36,
            RelaxCandidates =
            [
                new CutLabFloorRelaxCandidate { RoleKey = "payoffs", Floor = 15, CommanderRaise = 5 },
                new CutLabFloorRelaxCandidate { RoleKey = "ramp", Floor = 12, CommanderRaise = 3 },
            ],
        });

        Assert.Contains("68", message);
        Assert.Contains("63", message);
        Assert.Contains("36", message);
        Assert.Contains("Payoffs", message);
        Assert.Contains("Ramp", message);
    }

    [Fact]
    public void BuildFloorFeasibilityMessage_IncludesEachCandidatesRaiseAmount()
    {
        // Why: the counts-and-labels test above would still pass if every raise amount vanished.
        // Task 2 requires the amount to render, so this test must fail when the clause is removed.
        string message = CutLabViewModel.BuildFloorFeasibilityMessage(new CutLabFloorFeasibilityResult
        {
            RequiredNonlandSlots = 68,
            AvailableNonlandSlots = 63,
            LandsFloor = 36,
            RelaxCandidates =
            [
                new CutLabFloorRelaxCandidate { RoleKey = "payoffs", Floor = 15, CommanderRaise = 4 },
                new CutLabFloorRelaxCandidate { RoleKey = "engines", Floor = 12, CommanderRaise = 3 },
            ],
        });

        Assert.Contains("Payoffs (raised by 4)", message);
        Assert.Contains("Engines (raised by 3)", message);
    }

    [Fact]
    public void BuildFloorFeasibilityMessage_CandidateWithNoRaise_OmitsTheRaiseSuffix()
    {
        string message = CutLabViewModel.BuildFloorFeasibilityMessage(new CutLabFloorFeasibilityResult
        {
            RequiredNonlandSlots = 68,
            AvailableNonlandSlots = 63,
            LandsFloor = 36,
            RelaxCandidates =
            [
                new CutLabFloorRelaxCandidate { RoleKey = "engines", Floor = 12, CommanderRaise = null },
            ],
        });

        Assert.Contains("Engines", message);
        Assert.DoesNotContain("Engines (raised by", message);
        Assert.DoesNotContain("raised by 0", message);
    }

    [Fact]
    public void BuildFloorFeasibilityMessage_StatesTheEstimateIsConservative()
    {
        // Why: D-06a requires the copy to admit the estimate is conservative rather than precise.
        string message = CutLabViewModel.BuildFloorFeasibilityMessage(new CutLabFloorFeasibilityResult
        {
            RequiredNonlandSlots = 68,
            AvailableNonlandSlots = 63,
            LandsFloor = 36,
            RelaxCandidates =
            [
                new CutLabFloorRelaxCandidate { RoleKey = "payoffs", Floor = 15, CommanderRaise = 4 },
            ],
        });

        Assert.Contains("This is a conservative estimate", message);
        Assert.Contains("every engine is also a draw spell", message);
        Assert.Contains("may be larger", message);
    }

    [Fact]
    public void BuildFloorFeasibilityMessage_NoRelaxCandidates_OmitsTheActionSentence()
    {
        string message = CutLabViewModel.BuildFloorFeasibilityMessage(new CutLabFloorFeasibilityResult
        {
            RequiredNonlandSlots = 68,
            AvailableNonlandSlots = 63,
            LandsFloor = 36,
            RelaxCandidates = [],
        });

        Assert.DoesNotContain("Relax ", message);
        Assert.DoesNotContain("first.", message);
    }

    [Fact]
    public void ViewModel_TagRoles_ExposedPerCard()
    {
        CutLabViewModel model = BuildTagRoleModel(["draw", "protection"]);

        Assert.Equal(["draw", "protection"], model.TagRoleKeysByCardName["arcane signet"]);
    }

    [Fact]
    public void ViewModel_FlagOff_NoTagRoleKeys()
    {
        Assert.Empty(BuildTagRoleModel().TagRoleKeysByCardName);
    }

    [Fact]
    public void ModalData_IncludesTagRoleKeys()
    {
        CutLabViewModel model = BuildTagRoleModel(["draw", "protection"]);

        string json = System.Text.Json.JsonSerializer.Serialize(model.BuildCardModalData());

        Assert.Contains("\"tagRoleKeys\":\"draw,protection\"", json);
    }

    [Fact]
    public void ModalData_NoTagRoles_OmitsKey()
    {
        CutLabViewModel model = BuildTagRoleModel();

        var entry = model.BuildCardModalData()["Arcane Signet"];
        Assert.Equal("ramp", entry["roleKeys"]);
        Assert.DoesNotContain("tagRoleKeys", entry.Keys);
    }

    [Fact]
    public void RoleMemberView_TagSourced_OnlyInMatchingGroup()
    {
        CutLabViewModel model = BuildTagRoleModel(["draw"]);

        Assert.True(Assert.Single(model.RoleGroups.Single(group => group.RoleKey == "draw").Members).IsTagSourced);
        Assert.False(Assert.Single(model.RoleGroups.Single(group => group.RoleKey == "ramp").Members).IsTagSourced);
        Assert.False(Assert.Single(Assert.Single(model.TypeGroups).Members).IsTagSourced);
    }

    private static CutLabViewModel BuildTagRoleModel(IReadOnlyList<string>? tagRoles = null)
    {
        const string cardName = "Arcane Signet";
        var result = new CutLabProcessResult
        {
            State = new CutLabState { Pool = [new CutLabPoolCard { Name = cardName, TypeLine = "Artifact" }] },
            RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [cardName] = tagRoles is null ? ["ramp"] : ["ramp", .. tagRoles],
            },
        };
        if (tagRoles is not null)
        {
            result = result with
            {
                TagSourcedRolesByCardName = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
                {
                    [cardName] = tagRoles,
                },
            };
        }

        return CutLabViewModel.From(new CutLabRequest(), result);
    }

    private static IReadOnlyList<CutLabFloorRowView> BuildRows(
        IReadOnlyList<CutLabResolvedFloor> resolvedFloors,
        IReadOnlyDictionary<string, int>? countsByRole = null)
        => CutLabViewModel.BuildFloorRows(
            resolvedFloors,
            countsByRole ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
            "Focused");

    [Fact]
    public void BuildPlanPanel_Archetype_RowsIncludeNoneFirstThenSevenInCatalogOrder()
    {
        CutLabPlanPanelView panel = CutLabViewModel.BuildPlanPanel(null, [], false);
        Assert.Equal(string.Empty, panel.ArchetypeRows[0].Slug);
        Assert.Equal("No archetype", panel.ArchetypeRows[0].DisplayName);
        Assert.Equal("Cut Lab behaves exactly as it does today.", panel.ArchetypeRows[0].Definition);
        Assert.Equal("No strategies added, goals unchanged.", panel.ArchetypeRows[0].Detail);
        Assert.Equal("Adds: no strategies · Goals T3 / T3 / T6", panel.ArchetypeRows.Single(row => row.Slug == "value-engine").Detail);
        Assert.Equal(CutLabArchetypeCatalog.Entries.Select(entry => entry.Slug), panel.ArchetypeRows.Skip(1).Select(row => row.Slug));
    }

    [Theory]
    [InlineData("aggro-voltron", "Adds voltron, combat · Goals T2 / T3 / T5")]
    [InlineData("value-engine", "No strategies · Goals T3 / T3 / T6")]
    [InlineData("", "Behaves exactly as today.")]
    public void BuildPlanPanel_Archetype_ProvidesCondensedDetail(string slug, string expectedDetail)
    {
        CutLabPlanPanelView panel = CutLabViewModel.BuildPlanPanel(null, [], false);
        CutLabPlanArchetypeRowView row = panel.ArchetypeRows.Single(row => row.Slug == slug);

        Assert.Equal(expectedDetail, row.CondensedDetail);
    }

    [Fact]
    public void BuildPlanPanel_Archetype_SuggestedRowFlaggedWithReason_ChosenRowChecked()
    {
        CutLabPlanPanelView panel = CutLabViewModel.BuildPlanPanel(new CutLabPlanProfile { Archetype = "stax" }, [], false, new("turbo-combo", CutLabArchetypeConfidence.High, "Fast mana."));
        Assert.True(panel.ArchetypeRows.Single(row => row.Slug == "stax").IsChecked);
        Assert.True(panel.ArchetypeRows.Single(row => row.Slug == "turbo-combo").IsSuggested);
    }

    [Fact]
    public void BuildPlanPanel_Archetype_SuggestionReasonVisibleUntilDifferentArchetypeChosen()
    {
        CutLabArchetypeSuggestion suggestion = new("turbo-combo", CutLabArchetypeConfidence.High, "Fast mana.");

        CutLabPlanArchetypeRowView noChoice = CutLabViewModel.BuildPlanPanel(null, [], false, suggestion).ArchetypeRows.Single(row => row.Slug == "turbo-combo");
        CutLabPlanArchetypeRowView suggestedChoice = CutLabViewModel.BuildPlanPanel(new CutLabPlanProfile { Archetype = "turbo-combo" }, [], false, suggestion).ArchetypeRows.Single(row => row.Slug == "turbo-combo");
        CutLabPlanArchetypeRowView differentChoice = CutLabViewModel.BuildPlanPanel(new CutLabPlanProfile { Archetype = "stax" }, [], false, suggestion).ArchetypeRows.Single(row => row.Slug == "turbo-combo");

        Assert.True(noChoice.ShowSuggestionReason);
        Assert.True(suggestedChoice.ShowSuggestionReason);
        Assert.False(differentChoice.ShowSuggestionReason);
    }

    [Fact]
    public void BuildPlanPanel_Archetype_SuggestedBadgeHiddenWhenDifferentArchetypeChecked()
    {
        CutLabPlanPanelView panel = CutLabViewModel.BuildPlanPanel(new CutLabPlanProfile { Archetype = "stax" }, [], false, new("turbo-combo", CutLabArchetypeConfidence.High, "Fast mana."));

        CutLabPlanArchetypeRowView suggested = panel.ArchetypeRows.Single(row => row.Slug == "turbo-combo");
        Assert.True(suggested.IsSuggested);
        Assert.False(suggested.IsChecked);

        CutLabPlanPanelView chosenPanel = CutLabViewModel.BuildPlanPanel(new CutLabPlanProfile { Archetype = "turbo-combo" }, [], false, new("turbo-combo", CutLabArchetypeConfidence.High, "Fast mana."));
        CutLabPlanArchetypeRowView chosenSuggested = chosenPanel.ArchetypeRows.Single(row => row.Slug == "turbo-combo");
        Assert.True(chosenSuggested.IsSuggested);
        Assert.True(chosenSuggested.IsChecked);
    }

    [Fact]
    public void BuildPlanPanel_Archetype_PresetStrategyRowImpliedNotChecked()
    {
        CutLabPlanPanelView panel = CutLabViewModel.BuildPlanPanel(new CutLabPlanProfile { Archetype = "stax" }, [], false);
        CutLabPlanStrategyRowView row = panel.StrategyRows.Single(row => row.Slug == "stax");
        Assert.False(row.IsChecked);
        Assert.True(row.IsImpliedByArchetype);
    }

    [Fact]
    public void BuildPlanPanel_Archetype_PresetStrategyRowCheckedIsNotImplied()
    {
        CutLabPlanPanelView panel = CutLabViewModel.BuildPlanPanel(new CutLabPlanProfile { Archetype = "stax", GenericStrategies = ["stax"] }, [], false);
        CutLabPlanStrategyRowView row = panel.StrategyRows.Single(row => row.Slug == "stax");
        Assert.True(row.IsChecked);
        Assert.False(row.IsImpliedByArchetype);
    }

    [Fact]
    public void BuildPlanPanel_Archetype_NullSuggestion_NoBadgeNoReason()
    {
        CutLabPlanPanelView panel = CutLabViewModel.BuildPlanPanel(null, [], false);
        Assert.All(panel.ArchetypeRows, row => Assert.False(row.IsSuggested));
    }

    [Fact]
    public void BuildPlanPanel_Archetype_ArchetypeOnly_HidesZeroSelectionNotice()
    {
        CutLabPlanPanelView panel = CutLabViewModel.BuildPlanPanel(new CutLabPlanProfile { Archetype = "stax" }, [], false);
        Assert.False(panel.ZeroSelectionNotice);
    }

    private static CutLabResolvedFloor CreateResolvedFloor(
        string role,
        int bracketValue,
        int? commanderValue,
        int defaultValue,
        int floor,
        int resolvedBracket = 4,
        bool bracketWasFallback = false)
        => new()
        {
            Role = role,
            Floor = floor,
            IsUserSet = false,
            DefaultValue = defaultValue,
            BracketValue = bracketValue,
            CommanderValue = commanderValue,
            ResolvedBracket = resolvedBracket,
            BracketWasFallback = bracketWasFallback,
        };
}
