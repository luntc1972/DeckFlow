using DeckFlow.Core.CutLab;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Models;
using DeckFlow.Web.Models.Api;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.CutLab;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Tests for <see cref="CutLabUiPatchBuilder"/> covering server-authored patch projection and no-JS parity.</summary>
public sealed class CutLabUiPatchBuilderTests
{
    [Fact]
    public async Task BuildAsync_RoleOverride_PopulatesRoleKeysByCardName()
    {
        var state = CreateState() with { RoleOverrides = [new CutLabRoleOverride { Name = "Arcane Signet", Added = ["draw"] }] };
        var builder = CreateBuilder(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)));
        var patch = await builder.BuildAsync(state, "cEDH", ["Commander"], false);
        Assert.Contains("draw", patch.RoleKeysByCardName["arcane signet"]);
    }

    [Fact]
    public async Task UiPatch_IncludesTagRoleKeysAfterRoleEdit()
    {
        const string cardName = "Arcane Signet";
        var builder = CreateBuilder(new FakeAnalysisContextBuilder(workingList =>
        {
            CutLabAnalysisContext context = CreateAnalysisContext(workingList);
            return context with
            {
                AnalyzedCards = context.AnalyzedCards.Select(card => card.Name == cardName
                    ? card with { Roles = ["ramp", "draw", "protection"], TagSourcedRoles = ["draw", "protection"] }
                    : card).ToArray(),
                TagSourcedRolesByCardName = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
                {
                    [cardName] = ["draw", "protection"],
                },
            };
        }));
        var state = CreateState() with { RoleOverrides = [new CutLabRoleOverride { Name = cardName, Removed = ["protection"] }] };

        CutLabUiPatchDto patch = await builder.BuildAsync(state, "cEDH", ["Commander"], false);

        Assert.NotNull(patch.TagRoleKeysByCardName);
        Assert.Equal(["draw"], patch.TagRoleKeysByCardName["arcane signet"]);

        state = state with { RoleOverrides = [new CutLabRoleOverride { Name = cardName, Removed = ["draw", "protection"] }] };
        patch = await builder.BuildAsync(state, "cEDH", ["Commander"], false);

        Assert.NotNull(patch.TagRoleKeysByCardName);
        Assert.Empty(patch.TagRoleKeysByCardName);
    }

    [Fact]
    public async Task BuildAdjustPatch_Always_LeavesRoleKeysByCardNameEmpty()
    {
        var builder = CreateBuilder(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)));
        CutLabUiPatchDto patch = await builder.BuildAdjustPatchAsync(CreateState(), ["Commander"]);
        Assert.Empty(patch.RoleKeysByCardName);
        Assert.Null(patch.TagRoleKeysByCardName);
    }

    [Fact]
    public void AssignRoles_RoleOverride_BasicPlainsStaysLandsOnly()
    {
        CardFact fact = new() { Name = "Plains", Quantity = 1, TypeLine = "Basic Land — Plains", OracleText = "({T}: Add {W}.)", ManaValue = 0 };
        Assert.Equal(["lands"], CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UiPatch_FlagOn_PassesOverrideAppliedRoles(bool withAffinityFactory)
    {
        await AssertOverrideSimulationRoles(flagOn: true, withAffinityFactory);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UiPatch_FlagOff_PassesNullSimRoles(bool withAffinityFactory)
    {
        await AssertOverrideSimulationRoles(flagOn: false, withAffinityFactory);
    }

    private static async Task AssertOverrideSimulationRoles(bool flagOn, bool withAffinityFactory)
    {
        CutLabState state = CreateState() with
        {
            RoleOverrides = [new CutLabRoleOverride { Name = "Arcane Signet", Added = ["draw"] }],
        };
        var simulation = new FakeSimulationService();
        var builder = new CutLabUiPatchBuilder(
            new FakeAnalysisContextBuilder(pool => CreateAnalysisContext(pool)),
            simulation,
            CreateFloorResolver(),
            withAffinityFactory ? new AvailableThemesAffinityFactory() : null,
            new FixedSimMode(flagOn));

        await builder.BuildAsync(state, "cEDH", ["Commander"], false,
            planAffinities: withAffinityFactory ? null : new Dictionary<string, CutLabPlanAffinity>());

        CutLabSimRoles? snapshotRoles = Assert.Single(simulation.SnapshotRoles);
        CutLabSimRoles? deltaRoles = Assert.Single(simulation.DeltaRoles);
        if (flagOn)
        {
            CutLabSimRoles expected = CutLabSimRoles.From(CutLabRoleOverrideApplier.Apply(
                CreateAnalysisContext(state.Pool), state.RoleOverrides));
            foreach (CutLabSimRoles? roles in new[] { snapshotRoles, deltaRoles })
            {
                Assert.NotNull(roles);
                Assert.Equal(expected.Fingerprint, roles.Fingerprint);
                Assert.Equal(expected.Degraded, roles.Degraded);
                Assert.Contains("draw", roles.RolesFor("Arcane Signet")!);
            }
        }
        else
        {
            Assert.Null(snapshotRoles);
            Assert.Null(deltaRoles);
        }
    }

    private sealed class FixedSimMode(bool flagOn) : ICutLabSimMode
    {
        public bool FinalRolesOn => flagOn;
    }

    [Fact]
    public async Task BuildAsync_RoleOverride_ForwardsToSimulation()
    {
        CutLabState state = CreateState() with { RoleOverrides = [new CutLabRoleOverride { Name = "Arcane Signet", Added = ["draw"] }] };
        FakeSimulationService simulation = new();
        var builder = CreateBuilder(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)), simulation);
        await builder.BuildAsync(state, "cEDH", ["Commander"], false);
        Assert.NotNull(simulation.RoleOverrides);
        Assert.Same(state.RoleOverrides, simulation.RoleOverrides);
    }

    [Fact]
    public async Task BuildAsync_RoleOverride_RoleDataReflectsOverride()
    {
        CutLabState state = CreateState(pool: [Card("Commander", 1, isCommander: true, isLocked: true), Card("Forest", 1, typeLine: "Basic Land — Forest")]) with { RoleOverrides = [new CutLabRoleOverride { Name = "Forest", Added = ["draw"] }] };
        var builder = CreateBuilder(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)));
        var patch = await builder.BuildAsync(state, "cEDH", ["Commander"], false);
        Assert.Equal("Lands · Card draw", Assert.Single(patch.QuantityTuners, row => row.CardName == "Forest").RoleLabel);
    }

    [Fact]
    public async Task BuildAdjustPatch_DuplicateNormalizedLandOverrides_LastWins()
    {
        CutLabState state = CreateState(pool: [Card("Commander", 1, isCommander: true, isLocked: true), Card("Plains", 1, typeLine: "Basic Land — Plains")]) with
        {
            RoleOverrides =
            [
                new() { Name = "PLAINS", Added = ["tutor"] },
                new() { Name = "plains!", Added = ["draw"] },
            ],
        };
        var builder = CreateBuilder(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)));

        var patch = await builder.BuildAdjustPatchAsync(state, ["Commander"]);

        Assert.Equal("Lands · Card draw", Assert.Single(patch.QuantityTuners, row => row.CardName == "Plains").RoleLabel);
    }

    [Fact]
    public async Task BuildAdjustPatch_RoleOverride_LandTunerIncludesAddedDraw()
    {
        CutLabState state = CreateState(pool: [Card("Commander", 1, isCommander: true, isLocked: true), Card("Plains", 1, typeLine: "Basic Land — Plains")]) with
        {
            RoleOverrides = [new CutLabRoleOverride { Name = "Plains", Added = ["draw"] }],
        };
        var builder = CreateBuilder(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)));
        var patch = await builder.BuildAdjustPatchAsync(state, ["Commander"]);
        Assert.Equal("Lands · Card draw", Assert.Single(patch.QuantityTuners, row => row.CardName == "Plains").RoleLabel);
    }

    [Fact]
    public async Task BuildAsync_ReturnsServerAuthoredCountsAndExportEligibility()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true),
                Card("Basic Filler", quantity: 99, isLocked: true),
            ]);
        FakeAnalysisContextBuilder contextBuilder = new(workingList => CreateAnalysisContext(workingList));
        CutLabUiPatchBuilder builder = CreateBuilder(contextBuilder);
        IReadOnlyList<CutLabDecideFloorWarningDto> suppliedWarnings =
        [
            new CutLabDecideFloorWarningDto
            {
                Role = "ramp",
                NewCount = 0,
                Floor = 1,
                Message = "Use supplied warnings.",
            },
        ];

        CutLabUiPatchDto patch = await builder.BuildAsync(
            state,
            state.Intent.PlayExperience,
            ["Commander"],
            twinsEnabled: false,
            floorWarnings: suppliedWarnings);

        Assert.Equal(CutLabStateSerializer.Serialize(state), patch.CutLabStateJson);
        Assert.Equal(100, patch.CurrentCount);
        Assert.Equal(0, patch.CardsRemaining);
        Assert.True(patch.CanBuildExport);
        Assert.NotNull(patch.NextProposal);
        Assert.True(patch.NextProposal.IsTerminal);
        Assert.True(patch.NextProposal.IsAtTarget);
        Assert.False(patch.NextProposal.IsNothingToCut);
        Assert.Null(patch.ProposalDeltas);
        Assert.Same(suppliedWarnings, patch.FloorWarnings);
    }

    [Fact]
    public async Task BuildAsync_ReturnsCutsMadeAndWhatifOptionsFromServerState()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true),
                Card("Arcane Signet", quantity: 1),
                Card("Counterspell", quantity: 1),
                Card("Cut Card", quantity: 1),
                Card("Kept Card", quantity: 1),
                Card("Deferred Card", quantity: 1),
                Card("Locked Card", quantity: 1, isLocked: true),
                Card("Basic Filler", quantity: 98, isLocked: true),
            ],
            decisions:
            [
                new CutLabDecision
                {
                    CardName = "Cut Card",
                    Kind = CutLabDecisionKind.Accepted,
                    Round = CutLabCutRoundEngine.Round2Key,
                    Ordinal = 2,
                },
                new CutLabDecision
                {
                    CardName = "Counterspell",
                    Kind = CutLabDecisionKind.Accepted,
                    Round = CutLabCutRoundEngine.Round1Key,
                    Ordinal = 1,
                },
                new CutLabDecision { CardName = "Kept Card", Kind = CutLabDecisionKind.Deferred, Round = CutLabCutRoundEngine.Round1Key, Ordinal = 3 },
                new CutLabDecision { CardName = "Kept Card", Kind = CutLabDecisionKind.Rejected, Round = CutLabCutRoundEngine.Round2Key, Ordinal = 5 },
                new CutLabDecision { CardName = "Deferred Card", Kind = CutLabDecisionKind.Deferred, Round = CutLabCutRoundEngine.Round2Key, Ordinal = 4 },
                new CutLabDecision { CardName = "Locked Card", Kind = CutLabDecisionKind.Rejected, Round = CutLabCutRoundEngine.Round1Key, Ordinal = 6 },
            ]);
        CutLabUiPatchBuilder builder = CreateBuilder(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)));

        CutLabUiPatchDto patch = await builder.BuildAsync(
            state,
            state.Intent.PlayExperience,
            ["Commander"],
            twinsEnabled: false);

        Assert.Collection(
            patch.CutsMade,
            cut =>
            {
                Assert.Equal("Cut Card", cut.CardName);
                Assert.Equal(CutLabCutRoundEngine.Round2Label, cut.RoundLabel);
                Assert.Equal(2, cut.Ordinal);
            },
            cut =>
            {
                Assert.Equal("Counterspell", cut.CardName);
                Assert.Equal(CutLabCutRoundEngine.Round1FallbackLabel, cut.RoundLabel);
                Assert.Equal(1, cut.Ordinal);
            });

        Assert.Equal(typeof(IReadOnlyList<CutLabDecideCutRecordDto>), typeof(CutLabUiPatchDto).GetProperty("Kept")?.PropertyType);
        Assert.Equal(typeof(IReadOnlyList<CutLabDecideCutRecordDto>), typeof(CutLabUiPatchDto).GetProperty("Deferred")?.PropertyType);
        Assert.Equal("Kept Card", Assert.Single(patch.Kept).CardName);
        Assert.Equal("Deferred Card", Assert.Single(patch.Deferred).CardName);
        Assert.Equal(["Arcane Signet", "Deferred Card", "Kept Card"], patch.WhatifCardOutOptions);
        Assert.Equal(["Counterspell", "Cut Card"], patch.WhatifCardInOptions);
    }

    [Fact]
    public async Task BuildAsync_ReturnsGroupedStructuralFindings()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true),
                Card("Arcane Signet", quantity: 1),
                Card("Counterspell", quantity: 1),
                Card("Basic Filler", quantity: 99, isLocked: true),
            ],
            roleFloors:
            [
                new CutLabRoleFloor
                {
                    Role = "ramp",
                    Floor = 1,
                    IsUserSet = true,
                },
                new CutLabRoleFloor
                {
                    Role = "interaction-targeted",
                    Floor = 2,
                    IsUserSet = true,
                },
                new CutLabRoleFloor
                {
                    Role = "lands",
                    Floor = 0,
                    IsUserSet = true,
                },
                new CutLabRoleFloor
                {
                    Role = "draw",
                    Floor = 0,
                    IsUserSet = true,
                },
                new CutLabRoleFloor
                {
                    Role = "interaction-mass",
                    Floor = 0,
                    IsUserSet = true,
                },
                new CutLabRoleFloor
                {
                    Role = "protection",
                    Floor = 0,
                    IsUserSet = true,
                },
                new CutLabRoleFloor
                {
                    Role = "engines",
                    Floor = 0,
                    IsUserSet = true,
                },
                new CutLabRoleFloor
                {
                    Role = "payoffs",
                    Floor = 0,
                    IsUserSet = true,
                },
                new CutLabRoleFloor
                {
                    Role = "wincons",
                    Floor = 0,
                    IsUserSet = true,
                },
            ]);
        FakeAnalysisContextBuilder contextBuilder = new(workingList => CreateAnalysisContext(
            workingList,
            comboDataAvailable: false,
            categoryDataAvailable: false));
        CutLabUiPatchBuilder builder = CreateBuilder(contextBuilder);

        CutLabUiPatchDto patch = await builder.BuildAsync(
            state,
            state.Intent.PlayExperience,
            ["Commander"],
            twinsEnabled: false);

        Assert.False(patch.ComboDataAvailable);
        Assert.False(patch.CategoryDataAvailable);
        CutLabDecideFindingGroupDto weakFloorGroup = Assert.Single(
            patch.StructuralFindings,
            group => group.Kind == CutLabFindingKind.WeakFloorCase);
        Assert.Equal("Weak floor cases", weakFloorGroup.Heading);
        Assert.Collection(
            weakFloorGroup.Items,
            item =>
            {
                Assert.Equal(CutLabFindingKind.WeakFloorCase, item.Kind);
                Assert.Equal("Ramp is at 1 against a floor of 1 — every card in this role is effectively protected already.", item.Lead);
                Assert.Equal(["Arcane Signet"], item.Evidence);
            },
            item =>
            {
                Assert.Equal(CutLabFindingKind.WeakFloorCase, item.Kind);
                Assert.Equal("Targeted removal is at 1 against a floor of 2 — every card in this role is effectively protected already.", item.Lead);
                Assert.Equal(["Counterspell"], item.Evidence);
            });
    }

    /// <summary>
    /// Why: T-041-03 / D-01 / D-04. Pins the AJAX/patch-builder boundary that cut-lab.ts actually
    /// reads: the Slot Congestion heading, the structured Roles field flowing through
    /// CutLabDecideFindingDto, and the absence of the legacy overclaiming strings.
    /// </summary>
    [Fact]
    public async Task BuildAsync_FunctionalTwinsEnabled_ReturnsSlotCongestionFindingWithRoles()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true),
                Card("Twin Ramp A", quantity: 1, typeLine: "Artifact"),
                Card("Twin Ramp B", quantity: 1, typeLine: "Artifact"),
                Card("Twin Ramp C", quantity: 1, typeLine: "Artifact"),
                Card("Basic Filler", quantity: 96, isLocked: true),
            ]);
        FakeAnalysisContextBuilder contextBuilder = new(workingList => CreateAnalysisContext(workingList));
        CutLabUiPatchBuilder builder = CreateBuilder(contextBuilder);

        CutLabUiPatchDto patch = await builder.BuildAsync(
            state,
            state.Intent.PlayExperience,
            ["Commander"],
            twinsEnabled: true);

        CutLabDecideFindingGroupDto twinsGroup = Assert.Single(
            patch.StructuralFindings,
            group => group.Kind == CutLabFindingKind.FunctionalTwins);
        Assert.Equal("Slot Congestion", twinsGroup.Heading);
        CutLabDecideFindingDto twinsFinding = Assert.Single(twinsGroup.Items);
        Assert.Equal(["Ramp"], twinsFinding.Roles);
        Assert.Contains("exact mana value", twinsFinding.Lead, StringComparison.Ordinal);
        Assert.DoesNotContain("Functional twins", twinsFinding.Heading, StringComparison.Ordinal);
        Assert.DoesNotContain("costliest group", twinsFinding.Lead, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildAsync_RoundTripsCompleteComboBadgesAndComboProtectedFindings()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true),
                Card("Heliod, Sun-Crowned", quantity: 1),
                Card("Walking Ballista", quantity: 1),
                Card("Basic Filler", quantity: 97, isLocked: true),
            ]);
        FakeAnalysisContextBuilder contextBuilder = new(workingList => CreateAnalysisContext(workingList));
        CutLabUiPatchBuilder builder = CreateBuilder(contextBuilder);

        CutLabUiPatchDto patch = await builder.BuildAsync(
            state,
            state.Intent.PlayExperience,
            ["Commander"],
            twinsEnabled: false);

        CutLabDecideFindingGroupDto comboGroup = Assert.Single(
            patch.StructuralFindings,
            group => group.Kind == CutLabFindingKind.ComboProtected);
        Assert.Equal("Combo-protected cards", comboGroup.Heading);
        CutLabDecideFindingDto comboFinding = Assert.Single(comboGroup.Items);
        Assert.Equal(["Heliod, Sun-Crowned · MV 3", "Walking Ballista · MV 4"], comboFinding.Evidence);
        Assert.Equal(ComboBadgeState.CompletePiece, patch.ComboBadgeByCardName["Heliod, Sun-Crowned"].BadgeState);
        Assert.Equal("Infinite damage", patch.ComboBadgeByCardName["Heliod, Sun-Crowned"].Context);
        Assert.Equal(ComboBadgeState.CompletePiece, patch.ComboBadgeByCardName["Walking Ballista"].BadgeState);
    }

    /// <summary>
    /// Why: proposal names come from the deck while combo evidence comes from
    /// Spellbook, which can use a different apostrophe character for one card.
    /// </summary>
    [Fact]
    public void BuildNextProposal_CurlyApostropheCardName_StillCarriesItsFindingChips()
    {
        CutLabDecideNextProposalDto proposal = BuildNextProposalForTest("Lim-Dul’s Vault", "Lim-Dul's Vault");

        Assert.Contains("Combo-protected cards", proposal.FindingChips);
        Assert.DoesNotContain("Unrelated finding", proposal.FindingChips);
    }

    /// <summary>
    /// Why: a deck records double-faced cards by both faces while Spellbook
    /// supplies the front face, so the proposal chip needs the shared name form.
    /// </summary>
    [Fact]
    public void BuildNextProposal_DoubleFacedCardName_StillCarriesItsFindingChips()
    {
        CutLabDecideNextProposalDto proposal = BuildNextProposalForTest("Malakir Rebirth // Malakir Mire", "Malakir Rebirth");

        Assert.Contains("Combo-protected cards", proposal.FindingChips);
        Assert.DoesNotContain("Unrelated finding", proposal.FindingChips);
    }

    [Fact]
    public async Task BuildAsync_RoundTripsNearComboNeedsPartnerBadge()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true),
                Card("Demonic Consultation", quantity: 1),
                Card("Tainted Pact", quantity: 1),
                Card("Basic Filler", quantity: 97, isLocked: true),
            ]);
        FakeAnalysisContextBuilder contextBuilder = new(workingList => CreateAnalysisContext(workingList));
        CutLabUiPatchBuilder builder = CreateBuilder(contextBuilder);

        CutLabUiPatchDto patch = await builder.BuildAsync(
            state,
            state.Intent.PlayExperience,
            ["Commander"],
            twinsEnabled: false);

        Assert.Equal(ComboBadgeState.NeedsPartner, patch.ComboBadgeByCardName["Demonic Consultation"].BadgeState);
        Assert.Equal("Combo option: add Thassa's Oracle", patch.ComboBadgeByCardName["Demonic Consultation"].Context);
        Assert.Equal(ComboBadgeState.NeedsPartner, patch.ComboBadgeByCardName["Tainted Pact"].BadgeState);
    }

    [Fact]
    public async Task BuildAsync_LockedOvershootSetsNothingToCutAndReturnsAdvisory()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true, typeLine: "Legendary Creature"),
                Card("Wincon Sorcery", quantity: 1, isLocked: true, typeLine: "Sorcery"),
                Card("Payoff Creature", quantity: 1, isLocked: true, typeLine: "Creature"),
                Card("Basic Filler", quantity: 100, isLocked: true, typeLine: "Artifact"),
            ]);
        FakeAnalysisContextBuilder contextBuilder = new(workingList => CreateAnalysisContext(workingList));
        CutLabUiPatchBuilder builder = CreateBuilder(contextBuilder);

        CutLabUiPatchDto patch = await builder.BuildAsync(
            state,
            state.Intent.PlayExperience,
            ["Commander"],
            twinsEnabled: false);

        Assert.NotNull(patch.NextProposal);
        Assert.True(patch.NextProposal.IsTerminal);
        Assert.False(patch.NextProposal.IsAtTarget);
        Assert.True(patch.NextProposal.IsNothingToCut);
        Assert.NotNull(patch.LockedOvershootAdvisory);
        Assert.NotEmpty(patch.LockedOvershootAdvisory!.Groups);
    }

    [Fact]
    public async Task BuildAsync_ReturnsLockedOvershootAdvisoryAlongsideNextProposal()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true, typeLine: "Legendary Creature"),
                Card("Locked Stack", quantity: 105, isLocked: true, typeLine: "Artifact"),
                Card("Immediate Proposal", quantity: 1, typeLine: "Creature"),
                Card("Later Proposal", quantity: 1, typeLine: "Sorcery"),
            ]);
        FakeAnalysisContextBuilder contextBuilder = new(workingList => CreateAnalysisContext(workingList));
        CutLabUiPatchBuilder builder = CreateBuilder(contextBuilder);

        CutLabUiPatchDto patch = await builder.BuildAsync(
            state,
            state.Intent.PlayExperience,
            ["Commander"],
            twinsEnabled: false);

        Assert.NotNull(patch.NextProposal);
        Assert.False(patch.NextProposal.IsTerminal);
        Assert.Equal("Immediate Proposal", patch.NextProposal.CardName);
        Assert.NotNull(patch.LockedOvershootAdvisory);
        // Why: TargetDeckSize (100) counts the commander as one of the 100 slots, so a locked
        // commander plus 105 other locked cards is 106 locked total, 6 over target - not 5.
        Assert.Equal(6, patch.LockedOvershootAdvisory!.CardsOverTarget);
    }

    [Fact]
    public async Task BuildAsync_LockedOvershootAdvisory_GroupsFollowHeadroomOrder()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true, typeLine: "Legendary Creature"),
                Card("Persistent Petitioners", quantity: 99, isLocked: true, typeLine: "Creature"),
                Card("Deferred Card", quantity: 1, isLocked: true, typeLine: "Creature"),
                Card("Wincon Sorcery", quantity: 1, isLocked: true, typeLine: "Sorcery"),
            ],
            roleFloors:
            [
                new CutLabRoleFloor
                {
                    Role = "draw",
                    Floor = 10,
                    IsUserSet = true,
                },
                new CutLabRoleFloor
                {
                    Role = "payoffs",
                    Floor = 0,
                    IsUserSet = true,
                },
                new CutLabRoleFloor
                {
                    Role = "wincons",
                    Floor = 1,
                    IsUserSet = true,
                },
            ]);
        FakeAnalysisContextBuilder contextBuilder = new(workingList => CreateAnalysisContext(workingList));
        CutLabUiPatchBuilder builder = CreateBuilder(contextBuilder);

        CutLabUiPatchDto patch = await builder.BuildAsync(
            state,
            state.Intent.PlayExperience,
            ["Commander"],
            twinsEnabled: false);

        CutLabLockedOvershootAdvisoryDto advisory = Assert.IsType<CutLabLockedOvershootAdvisoryDto>(patch.LockedOvershootAdvisory);
        Assert.Collection(
            advisory.Groups,
            group => Assert.Equal(["Persistent Petitioners"], group.CardNames),
            group => Assert.Equal(["Deferred Card"], group.CardNames),
            group => Assert.Equal(["Wincon Sorcery"], group.CardNames));
    }

    [Fact]
    public async Task BuildAsync_MatchesCutLabViewModelForNoJsParityFields()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true, typeLine: "Legendary Creature"),
                Card("Arcane Signet", quantity: 1, typeLine: "Artifact"),
                Card("Persistent Petitioners", quantity: 1, typeLine: "Creature"),
                Card("Basic Filler", quantity: 98, isLocked: true, typeLine: "Artifact"),
            ],
            roleFloors:
            [
                new CutLabRoleFloor
                {
                    Role = "ramp",
                    Floor = 1,
                    IsUserSet = true,
                },
            ]);
        FakeAnalysisContextBuilder contextBuilder = new(workingList => CreateAnalysisContext(workingList));
        FakeSimulationService simulationService = new();
        CutLabUiPatchBuilder builder = CreateBuilder(contextBuilder, simulationService);
        IReadOnlyList<CutLabResolvedFloor> resolvedFloors = CreateFloorResolver().Resolve(state, commanderManaValue: 3, ["Commander"]);

        CutLabUiPatchDto patch = await builder.BuildAsync(
            state,
            state.Intent.PlayExperience,
            ["Commander"],
            twinsEnabled: false);
        CutLabViewModel viewModel = BuildViewModel(state, resolvedFloors, contextBuilder, simulationService);

        Assert.Equal(viewModel.CurrentCount, patch.CurrentCount);
        Assert.Equal(viewModel.CurrentCount == 100, patch.CanBuildExport);
        Assert.Equal(viewModel.Proposal.FloorWarnings, patch.FloorWarnings.Select(warning => warning.Message).ToArray());
        Assert.Equal(viewModel.CutsMade.Count, patch.CutsMade.Count);
        Assert.Equal(viewModel.WhatifCardOutOptions, patch.WhatifCardOutOptions);
        Assert.Equal(viewModel.WhatifCardInOptions, patch.WhatifCardInOptions);
        Assert.Equal(viewModel.AddableBasics, patch.AddableBasics);

        Assert.Collection(
            patch.QuantityTuners,
            row =>
            {
                CutLabTunableRowView viewRow = Assert.Single(viewModel.WorkingListRows, candidate => candidate.Name == row.CardName);
                Assert.Equal("Commander", row.CardName);
                Assert.Equal(viewRow.RoleLabel, row.RoleLabel);
                Assert.Equal(viewRow.CurrentQuantity, row.CurrentQuantity);
                Assert.Equal(viewRow.LegalMax, row.LegalMax);
                Assert.Equal(viewRow.IsLegalMultiple, row.IsLegalMultiple);
                Assert.Equal(viewRow.IsAddedBasic, row.IsAddedBasic);
                Assert.True(row.IsLockedOrCommander);
                Assert.True(row.AddDisabled);
                Assert.True(row.RemoveDisabled);
            },
            row =>
            {
                CutLabTunableRowView viewRow = Assert.Single(viewModel.WorkingListRows, candidate => candidate.Name == row.CardName);
                Assert.Equal("Arcane Signet", row.CardName);
                Assert.Equal(viewRow.RoleLabel, row.RoleLabel);
                Assert.Equal(viewRow.CurrentQuantity, row.CurrentQuantity);
                Assert.Equal(viewRow.LegalMax, row.LegalMax);
                Assert.Equal(viewRow.IsLegalMultiple, row.IsLegalMultiple);
                Assert.False(row.IsLockedOrCommander);
                Assert.True(row.AddDisabled);
                Assert.False(row.RemoveDisabled);
            },
            row =>
            {
                CutLabTunableRowView viewRow = Assert.Single(viewModel.WorkingListRows, candidate => candidate.Name == row.CardName);
                Assert.Equal("Persistent Petitioners", row.CardName);
                Assert.Equal(viewRow.RoleLabel, row.RoleLabel);
                Assert.Equal(viewRow.CurrentQuantity, row.CurrentQuantity);
                Assert.Equal(viewRow.LegalMax, row.LegalMax);
                Assert.Equal(viewRow.IsLegalMultiple, row.IsLegalMultiple);
                Assert.False(row.IsLockedOrCommander);
                Assert.False(row.AddDisabled);
                Assert.False(row.RemoveDisabled);
            },
            row =>
            {
                CutLabTunableRowView viewRow = Assert.Single(viewModel.WorkingListRows, candidate => candidate.Name == row.CardName);
                Assert.Equal("Basic Filler", row.CardName);
                Assert.Equal(viewRow.RoleLabel, row.RoleLabel);
                Assert.Equal(viewRow.CurrentQuantity, row.CurrentQuantity);
                Assert.Equal(viewRow.LegalMax, row.LegalMax);
                Assert.Equal(viewRow.IsLegalMultiple, row.IsLegalMultiple);
                Assert.True(row.IsLockedOrCommander);
                Assert.True(row.AddDisabled);
                Assert.True(row.RemoveDisabled);
            });
    }

    [Fact]
    public async Task BuildAsync_ReconcilesTunerRowsAndAddableBasics_WhenBasicAddedOrRemoved()
    {
        CutLabState addedState = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true, typeLine: "Legendary Creature"),
                Card("Arcane Signet", quantity: 1, typeLine: "Artifact"),
                Card("Basic Filler", quantity: 98, isLocked: true, typeLine: "Artifact"),
            ],
            quantityAdjustments:
            [
                new CutLabQuantityAdjustment
                {
                    Name = "Forest",
                    Delta = 1,
                    IsAddedBasic = true,
                },
            ]);
        CutLabState removedState = addedState with
        {
            QuantityAdjustments =
            [
                new CutLabQuantityAdjustment
                {
                    Name = "Forest",
                    Delta = 1,
                    IsAddedBasic = true,
                },
                new CutLabQuantityAdjustment
                {
                    Name = "Forest",
                    Delta = -1,
                    IsAddedBasic = true,
                },
            ],
        };
        FakeAnalysisContextBuilder contextBuilder = new(workingList => CreateAnalysisContext(workingList));
        FakeSimulationService simulationService = new();
        CutLabUiPatchBuilder builder = CreateBuilder(contextBuilder, simulationService);

        CutLabUiPatchDto addedPatch = await builder.BuildAsync(
            addedState,
            addedState.Intent.PlayExperience,
            ["Commander"],
            twinsEnabled: false);
        CutLabViewModel addedViewModel = BuildViewModel(
            addedState,
            CreateFloorResolver().Resolve(addedState, commanderManaValue: 3, ["Commander"]),
            contextBuilder,
            simulationService);

        Assert.Contains(addedPatch.QuantityTuners, row => row.CardName == "Forest" && row.IsAddedBasic);
        Assert.DoesNotContain("Forest", addedPatch.AddableBasics);
        Assert.Equal(addedViewModel.AddableBasics, addedPatch.AddableBasics);
        Assert.Contains(addedViewModel.WorkingListRows, row => row.Name == "Forest" && row.IsAddedBasic);

        CutLabUiPatchDto removedPatch = await builder.BuildAsync(
            removedState,
            removedState.Intent.PlayExperience,
            ["Commander"],
            twinsEnabled: false);
        CutLabViewModel removedViewModel = BuildViewModel(
            removedState,
            CreateFloorResolver().Resolve(removedState, commanderManaValue: 3, ["Commander"]),
            contextBuilder,
            simulationService);

        Assert.DoesNotContain(removedPatch.QuantityTuners, row => row.CardName == "Forest");
        Assert.Contains("Forest", removedPatch.AddableBasics);
        Assert.Equal(removedViewModel.AddableBasics, removedPatch.AddableBasics);
        Assert.DoesNotContain(removedViewModel.WorkingListRows, row => row.Name == "Forest");
    }

    [Fact]
    public async Task BuildAsync_ThemeAvailabilityFromFactory_LabelsRoundOneCutOffTheme()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true),
                Card("Cut Card", quantity: 1),
                Card("Basic Filler", quantity: 100, isLocked: true),
            ],
            decisions:
            [
                new CutLabDecision
                {
                    CardName = "Cut Card",
                    Kind = CutLabDecisionKind.Accepted,
                    Round = CutLabCutRoundEngine.Round1Key,
                    Ordinal = 1,
                },
            ]);
        CutLabUiPatchBuilder builder = new(
            new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)),
            new FakeSimulationService(),
            CreateFloorResolver(),
            new AvailableThemesAffinityFactory());

        CutLabUiPatchDto patch = await builder.BuildAsync(state, state.Intent.PlayExperience, ["Commander"], twinsEnabled: false);

        Assert.Equal(CutLabCutRoundEngine.Round1Label, Assert.Single(patch.CutsMade).RoundLabel);
    }

    [Fact]
    public async Task BuildAdjustPatch_ReturnsLightAdjustProjectionWithoutAnalysisOrSimulation()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true, typeLine: "Legendary Creature"),
                Card("Arcane Signet", quantity: 1, typeLine: "Artifact"),
                Card("Cut Card", quantity: 1, typeLine: "Artifact"),
                Card("Basic Filler", quantity: 99, isLocked: true, typeLine: "Artifact"),
            ],
            decisions:
            [
                new CutLabDecision
                {
                    CardName = "Cut Card",
                    Kind = CutLabDecisionKind.Accepted,
                    Round = CutLabCutRoundEngine.Round1Key,
                    Ordinal = 1,
                    CheckedCommanderThemesAvailable = true,
                },
            ],
            quantityAdjustments:
            [
                new CutLabQuantityAdjustment
                {
                    Name = "Arcane Signet",
                    Delta = 1,
                },
                new CutLabQuantityAdjustment
                {
                    Name = "Forest",
                    Delta = 1,
                    IsAddedBasic = true,
                },
            ]);
        FakeAnalysisContextBuilder contextBuilder = new(workingList => CreateAnalysisContext(workingList))
        {
            ThrowOnBuild = true,
        };
        FakeSimulationService simulationService = new()
        {
            ThrowOnComputeProposalDeltas = true,
        };
        CutLabUiPatchBuilder builder = CreateBuilder(contextBuilder, simulationService);

        CutLabUiPatchDto patch = await builder.BuildAdjustPatchAsync(state, ["Commander"]);

        Assert.Equal(CutLabStateSerializer.Serialize(state), patch.CutLabStateJson);
        Assert.Equal(102, patch.CurrentCount);
        Assert.Equal(2, patch.CardsRemaining);
        Assert.False(patch.CanBuildExport);
        Assert.Null(patch.NextProposal);
        Assert.Null(patch.ProposalDeltas);
        Assert.Empty(patch.StructuralFindings);
        Assert.Empty(patch.FloorWarnings);
        Assert.Collection(
            patch.CutsMade,
            cut =>
            {
                Assert.Equal("Cut Card", cut.CardName);
                Assert.Equal(CutLabCutRoundEngine.Round1Key, cut.RoundKey);
                Assert.Equal(CutLabCutRoundEngine.Round1Label, cut.RoundLabel);
                Assert.Equal(1, cut.Ordinal);
            });
        Assert.False(patch.ComboDataAvailable);
        Assert.False(patch.CategoryDataAvailable);
        Assert.Equal(["Arcane Signet", "Forest"], patch.WhatifCardOutOptions);
        Assert.Equal(["Cut Card"], patch.WhatifCardInOptions);
        Assert.Equal(
            CutLabBasicLands.Names.Where(name => !string.Equals(name, "Forest", StringComparison.OrdinalIgnoreCase)).ToArray(),
            patch.AddableBasics);
        Assert.Contains(patch.QuantityTuners, row => row.CardName == "Arcane Signet" && row.CurrentQuantity == 1 && row.AddDisabled);
        Assert.Contains(patch.QuantityTuners, row => row.CardName == "Forest" && row.CurrentQuantity == 1 && row.IsAddedBasic && row.RoleLabel == "Lands");
        Assert.Equal(0, contextBuilder.BuildCalls);
        Assert.Equal(0, simulationService.ComputeProposalDeltasCalls);
    }

    [Fact]
    public void BuildAdjustPatch_SerializesPopupCardTextPatchWithoutExplicitNullRichFields()
    {
        CutLabCardTextView view = new()
        {
            Cmc = 4,
            CastPercent = 92.1,
        };

        string json = JsonSerializer.Serialize(view, CreateMvcJsonSerializerOptions());
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;

        Assert.False(root.TryGetProperty("typeLine", out _));
        Assert.False(root.TryGetProperty("manaCost", out _));
        Assert.False(root.TryGetProperty("setCode", out _));
        Assert.False(root.TryGetProperty("collectorNumber", out _));
        Assert.False(root.TryGetProperty("oracleText", out _));
        Assert.False(root.TryGetProperty("power", out _));
        Assert.False(root.TryGetProperty("toughness", out _));
        Assert.Equal(4, root.GetProperty("cmc").GetInt32());
        Assert.Equal(92.1, root.GetProperty("castPercent").GetDouble());
    }

    [Fact]
    public async Task BuildAdjustPatch_LeavesComboBadgeMapEmpty()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true),
                Card("Heliod, Sun-Crowned", quantity: 1),
                Card("Walking Ballista", quantity: 1),
                Card("Basic Filler", quantity: 97, isLocked: true),
            ]);
        FakeAnalysisContextBuilder contextBuilder = new(workingList => CreateAnalysisContext(workingList))
        {
            ThrowOnBuild = true,
        };
        CutLabUiPatchBuilder builder = CreateBuilder(contextBuilder);

        CutLabUiPatchDto patch = await builder.BuildAdjustPatchAsync(state, ["Commander"]);

        Assert.Empty(patch.StructuralFindings);
        Assert.Empty(patch.ComboBadgeByCardName);
        Assert.False(patch.ComboDataAvailable);
    }

    [Fact]
    public async Task BuildAdjustPatch_ReturnsTerminalAtTargetProposalWhenAdjustedWorkingListHitsOneHundred()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true, typeLine: "Legendary Creature"),
                Card("Forest", quantity: 1, typeLine: "Basic Land — Forest"),
                Card("Basic Filler", quantity: 97, isLocked: true, typeLine: "Artifact"),
            ],
            quantityAdjustments:
            [
                new CutLabQuantityAdjustment
                {
                    Name = "Forest",
                    Delta = 1,
                },
            ]);
        FakeAnalysisContextBuilder contextBuilder = new(workingList => CreateAnalysisContext(workingList))
        {
            ThrowOnBuild = true,
        };
        FakeSimulationService simulationService = new()
        {
            ThrowOnComputeProposalDeltas = true,
        };
        CutLabUiPatchBuilder builder = CreateBuilder(contextBuilder, simulationService);

        CutLabUiPatchDto patch = await builder.BuildAdjustPatchAsync(state, ["Commander"]);

        Assert.Equal(100, patch.CurrentCount);
        Assert.Equal(0, patch.CardsRemaining);
        Assert.True(patch.CanBuildExport);
        Assert.NotNull(patch.NextProposal);
        Assert.True(patch.NextProposal.IsTerminal);
        Assert.True(patch.NextProposal.IsAtTarget);
        Assert.Equal(CutLabViewModel.ComposeProposalGlance(null, CutLabMessages.NoChangeMessage), patch.NextProposal.GlanceLine);
        Assert.False(patch.NextProposal.IsNothingToCut);
        Assert.Equal(0, contextBuilder.BuildCalls);
        Assert.Equal(0, simulationService.ComputeProposalDeltasCalls);
    }

    [Theory]
    [InlineData(97, 0, 99, false)]
    [InlineData(98, 1, 101, false)]
    public async Task BuildAdjustPatch_DoesNotReturnTerminalProposalWhenAdjustedWorkingListIsNotAtTarget(
        int fillerQuantity,
        int signetDelta,
        int expectedCount,
        bool expectedCanBuildExport)
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true, typeLine: "Legendary Creature"),
                Card("Forest", quantity: 1, typeLine: "Basic Land — Forest"),
                Card("Basic Filler", quantity: fillerQuantity, isLocked: true, typeLine: "Artifact"),
            ],
            quantityAdjustments: signetDelta == 0
                ? []
                :
                [
                    new CutLabQuantityAdjustment
                    {
                        Name = "Forest",
                        Delta = signetDelta,
                    },
                ]);
        FakeAnalysisContextBuilder contextBuilder = new(workingList => CreateAnalysisContext(workingList))
        {
            ThrowOnBuild = true,
        };
        FakeSimulationService simulationService = new()
        {
            ThrowOnComputeProposalDeltas = true,
        };
        CutLabUiPatchBuilder builder = CreateBuilder(contextBuilder, simulationService);
        CutLabUiPatchDto patch = await builder.BuildAdjustPatchAsync(state, ["Commander"]);

        Assert.Equal(expectedCount, patch.CurrentCount);
        Assert.Equal(expectedCanBuildExport, patch.CanBuildExport);
        Assert.Null(patch.NextProposal);
        Assert.Equal(0, contextBuilder.BuildCalls);
        Assert.Equal(0, simulationService.ComputeProposalDeltasCalls);
    }

    [Fact]
    public async Task BuildAsync_EmptyPersistedRoleFloors_StillResolvesNonEmptyDefaults()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true),
                Card("Basic Filler", quantity: 99, isLocked: true),
            ],
            roleFloors: []);
        FakeAnalysisContextBuilder contextBuilder = new(workingList => CreateAnalysisContext(workingList));
        CutLabUiPatchBuilder builder = CreateBuilder(contextBuilder);

        CutLabUiPatchDto patch = await builder.BuildAsync(
            state,
            state.Intent.PlayExperience,
            ["Commander"],
            twinsEnabled: false);

        Assert.Contains(
            patch.StructuralFindings.SelectMany(group => group.Items),
            item => item.Lead.Contains("suggested floor", StringComparison.Ordinal));
    }

    [Fact]
    public void AddDeckFlowCutLabServices_RegistersCutLabUiPatchBuilder()
    {
        ServiceCollection services = new();

        services.AddDeckFlowCutLabServices();

        ServiceDescriptor descriptor = Assert.Single(
            services,
            candidate => candidate.ServiceType == typeof(ICutLabUiPatchBuilder));
        Assert.Equal(typeof(CutLabUiPatchBuilder), descriptor.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
    }

    [Fact]
    public void BuildComboBadgeByCardName_UsesRawMixedCasePunctuatedPoolName()
    {
        IReadOnlyList<CutLabPoolCard> pool =
        [
            Card("Commander", quantity: 1, isCommander: true, isLocked: true),
            Card("Heliod, Sun-Crowned"),
            Card("Walking Ballista"),
        ];

        IReadOnlyDictionary<string, CutLabDecideComboBadgeDto> badges = InvokeBuildComboBadgeByCardName(
            pool,
            CompleteComboMembership("Heliod, Sun-Crowned", "Walking Ballista"));

        Assert.True(badges.ContainsKey("Heliod, Sun-Crowned"));
        Assert.Equal(ComboBadgeState.CompletePiece, badges["Heliod, Sun-Crowned"].BadgeState);
        Assert.Equal("Infinite damage", badges["Heliod, Sun-Crowned"].Context);
        Assert.False(badges.ContainsKey(CutLabCardNames.Normalize("Heliod, Sun-Crowned")));
    }

    [Fact]
    public void BuildComboBadgeByCardName_EmitsEachRawDfcForm()
    {
        IReadOnlyList<CutLabPoolCard> pool =
        [
            Card("Malakir Rebirth // Malakir Mire"),
            Card("Malakir Rebirth"),
            Card("Walking Ballista"),
        ];

        IReadOnlyDictionary<string, CutLabDecideComboBadgeDto> badges = InvokeBuildComboBadgeByCardName(
            pool,
            CompleteComboMembership("Malakir Rebirth", "Walking Ballista"));

        Assert.True(badges.ContainsKey("Malakir Rebirth // Malakir Mire"));
        Assert.True(badges.ContainsKey("Malakir Rebirth"));
        Assert.Equal(ComboBadgeState.CompletePiece, badges["Malakir Rebirth // Malakir Mire"].BadgeState);
        Assert.Equal(ComboBadgeState.CompletePiece, badges["Malakir Rebirth"].BadgeState);
    }

    [Fact]
    public void BuildComboBadgeByCardName_PreservesDistinctRawPoolNamesThatDifferOnlyByCase()
    {
        IReadOnlyList<CutLabPoolCard> pool =
        [
            Card("Walking Ballista"),
            Card("walking ballista"),
        ];

        IReadOnlyDictionary<string, CutLabDecideComboBadgeDto> badges = InvokeBuildComboBadgeByCardName(
            pool,
            CompleteComboMembership("Walking Ballista", "Heliod, Sun-Crowned"));

        Assert.True(badges.ContainsKey("Walking Ballista"));
        Assert.True(badges.ContainsKey("walking ballista"));
        Assert.Equal(2, badges.Count);
    }

    private static IReadOnlyDictionary<string, CutLabDecideComboBadgeDto> InvokeBuildComboBadgeByCardName(
        IReadOnlyList<CutLabPoolCard> pool,
        IReadOnlyDictionary<string, CutLabCardComboMembership> cardComboMembership)
    {
        MethodInfo method = typeof(CutLabUiPatchBuilder).GetMethod("BuildComboBadgeByCardName", BindingFlags.NonPublic | BindingFlags.Static)!;
        return Assert.IsAssignableFrom<IReadOnlyDictionary<string, CutLabDecideComboBadgeDto>>(
            method.Invoke(null, [pool, cardComboMembership]));
    }

    private static IReadOnlyDictionary<string, CutLabCardComboMembership> CompleteComboMembership(params string[] cardNames)
    {
        SpellbookCombo combo = new(cardNames, ["Infinite damage"], "Remove a counter to loop.");
        Dictionary<string, CutLabCardComboMembership> cardComboMembership = new(CutLabCardNames.Comparer);
        foreach (string cardName in cardNames)
        {
            cardComboMembership[CutLabCardNames.Normalize(cardName)] = new CutLabCardComboMembership([combo], []);
        }

        return cardComboMembership;
    }

    private static CutLabViewModel BuildViewModel(
        CutLabState state,
        IReadOnlyList<CutLabResolvedFloor> resolvedFloors,
        FakeAnalysisContextBuilder contextBuilder,
        FakeSimulationService simulationService)
    {
        IReadOnlyDictionary<string, int> floorByRole = resolvedFloors.ToDictionary(
            floor => floor.Role,
            floor => floor.Floor,
            StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<CutLabPoolCard> workingList = CutLabWorkingList.Derive(state.Pool, state.Decisions, state.QuantityAdjustments);
        CutLabAnalysisContext context = contextBuilder.BuildAsync(
            workingList,
            state.Intent.PlayExperience,
            ["Commander"]).GetAwaiter().GetResult();
        (CutLabStructuralFindingsResult findings, CutLabRoundPlan roundPlan) = CutLabCutRoundEngine.BuildFindingsAndRoundPlan(
            workingList,
            context,
            floorByRole,
            state.Decisions,
            twinsEnabled: false);
        CutLabProposalDeltas? deltas = roundPlan.NextProposal is null
            ? null
            : simulationService.ComputeProposalDeltas(
                workingList,
                roundPlan.NextProposal.CardName,
                state.Intent.PlayExperience,
                goals: state.Goals).GetAwaiter().GetResult();
        CutLabProcessResult result = new()
        {
            State = state,
            SerializedStateJson = CutLabStateSerializer.Serialize(state),
            HasResult = true,
            RoleAssignmentsByCardName = context.RolesByCardName,
            ResolvedFloors = resolvedFloors,
            Findings = findings,
            RoundPlan = roundPlan,
            InitialProposalDeltas = deltas,
        };
        CutLabRequest request = new()
        {
            CutLabStateJson = result.SerializedStateJson,
            PlayExperience = state.Intent.PlayExperience,
        };

        return CutLabViewModel.From(request, result);
    }

    private sealed class AvailableThemesAffinityFactory : ICutLabPlanAffinityFactory
    {
        public Task<CutLabPlanAffinityFactoryResult> BuildAsync(
            CutLabPlanProfile? planProfile,
            IReadOnlyList<CutLabAnalyzedCard> analyzedCards,
            IReadOnlyList<string> commanderNames,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new CutLabPlanAffinityFactoryResult(null, true));
    }

    private static CutLabUiPatchBuilder CreateBuilder(
        FakeAnalysisContextBuilder contextBuilder,
        FakeSimulationService? simulationService = null,
        ICutLabFloorResolver? floorResolver = null)
        => new(
            contextBuilder,
            simulationService ?? new FakeSimulationService(),
            floorResolver ?? CreateFloorResolver());

    private static ICutLabFloorResolver CreateFloorResolver()
        => new CutLabFloorResolver(null, null, null, null);

    private static JsonSerializerOptions CreateMvcJsonSerializerOptions()
    {
        JsonSerializerOptions options = new(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private static CutLabDecideNextProposalDto BuildNextProposalForTest(string proposalCardName, string evidenceCardName)
    {
        MethodInfo method = typeof(CutLabUiPatchBuilder).GetMethod("BuildNextProposal", BindingFlags.NonPublic | BindingFlags.Static)!;
        CutLabRoundQueueItem nextProposal = new(proposalCardName, CutLabCutRoundEngine.Round3Key, CutLabCutRoundEngine.Round3Label, 0, []);
        CutLabRoundPlan roundPlan = new() { Queue = [nextProposal], NextProposal = nextProposal, CardsRemainingToTarget = 1 };
        CutLabStructuralFindingsResult findings = new(
            [
                new CutLabFinding(CutLabFindingKind.ComboProtected, "Combo-protected cards", "matched", [new CutLabFindingEvidence(evidenceCardName, null)]),
                new CutLabFinding(CutLabFindingKind.CurveCongestion, "Unrelated finding", "unmatched", [new CutLabFindingEvidence("Genuinely Different Card", null)]),
            ],
            true,
            true);

        return Assert.IsType<CutLabDecideNextProposalDto>(method.Invoke(null, [roundPlan, findings]));
    }

    private static CutLabState CreateState(
        IReadOnlyList<CutLabPoolCard>? pool = null,
        IReadOnlyList<CutLabDecision>? decisions = null,
        IReadOnlyList<CutLabRoleFloor>? roleFloors = null,
        IReadOnlyList<CutLabQuantityAdjustment>? quantityAdjustments = null)
        => new()
        {
            Commander = "Commander",
            Pool = pool ?? [Card("Commander", quantity: 1, isCommander: true, isLocked: true), Card("Arcane Signet", quantity: 1), Card("Counterspell", quantity: 1), Card("Basic Filler", quantity: 99, isLocked: true)],
            Decisions = decisions ?? [],
            RoleFloors = roleFloors ?? [],
            QuantityAdjustments = quantityAdjustments ?? [],
            Intent = new CutLabIntent
            {
                PlayExperience = "Focused",
                Bracket = 3,
            },
        };

    private static CutLabPoolCard Card(
        string name,
        int quantity = 1,
        bool isCommander = false,
        bool isLocked = false,
        string? typeLine = null)
        => new()
        {
            Name = name,
            Quantity = quantity,
            TypeLine = typeLine ?? (isCommander ? "Legendary Creature" : "Spell"),
            IsCommander = isCommander,
            IsLocked = isLocked,
        };

    private static CutLabAnalysisContext CreateAnalysisContext(
        IReadOnlyList<CutLabPoolCard>? workingList = null,
        bool comboDataAvailable = true,
        bool categoryDataAvailable = true)
    {
        IReadOnlyList<CutLabPoolCard> cards = workingList ?? [Card("Commander", quantity: 1, isCommander: true, isLocked: true), Card("Counterspell", quantity: 1), Card("Basic Filler", quantity: 99, isLocked: true)];
        List<CutLabAnalyzedCard> analyzedCards = [];
        Dictionary<string, IReadOnlyList<string>> rolesByCardName = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> roleCounts = new(StringComparer.OrdinalIgnoreCase);

        foreach (CutLabPoolCard card in cards)
        {
            IReadOnlyList<string> roles = card.Name switch
            {
                "Arcane Signet" => ["ramp"],
                "Counterspell" => ["interaction-targeted"],
                "Persistent Petitioners" => ["draw"],
                "Wincon Sorcery" => ["wincons"],
                "Forest" => ["lands"],
                "Round 1 Card" => ["engines"],
                "Round 2 Card" => ["draw"],
                "Deferred Card" => ["payoffs"],
                "Twin Ramp A" or "Twin Ramp B" or "Twin Ramp C" => ["ramp"],
                _ => [],
            };

            rolesByCardName[card.Name] = roles;
            foreach (string role in roles)
            {
                roleCounts[role] = roleCounts.TryGetValue(role, out int count) ? count + card.Quantity : card.Quantity;
            }

            double manaValue = card.Name switch
            {
                "Arcane Signet" => 2,
                "Counterspell" => 2,
                "Persistent Petitioners" => 2,
                "Wincon Sorcery" => 4,
                "Heliod, Sun-Crowned" => 3,
                "Walking Ballista" => 4,
                "Demonic Consultation" => 1,
                "Tainted Pact" => 2,
                "Round 1 Card" => 1,
                "Helper Card" => 4,
                "Round 2 Card" => 3,
                "Support Card" => 4,
                "Deferred Card" => 5,
                "Twin Ramp A" or "Twin Ramp B" or "Twin Ramp C" => 2,
                _ => 1,
            };
            bool isLand = card.TypeLine.Contains("Land", StringComparison.OrdinalIgnoreCase);

            analyzedCards.Add(new CutLabAnalyzedCard(card.Name, manaValue, isLand, roles, [])
            {
                Quantity = card.Quantity,
                TypeLine = card.TypeLine,
            });
        }

        IReadOnlyList<SpellbookCombo> completeCombos = [];
        IReadOnlyList<SpellbookAlmostCombo> almostCombos = [];
        if (cards.Any(card => card.Name == "Round 1 Card") || cards.Any(card => card.Name == "Round 2 Card"))
        {
            almostCombos =
            [
                new SpellbookAlmostCombo("Missing Piece A", ["Round 1 Card", "Helper Card"], ["Win"], "Assemble both."),
                new SpellbookAlmostCombo("Missing Piece B", ["Round 2 Card", "Support Card"], ["Value"], "Assemble both."),
            ];
        }
        else if (cards.Any(card => card.Name == "Heliod, Sun-Crowned") && cards.Any(card => card.Name == "Walking Ballista"))
        {
            completeCombos =
            [
                new SpellbookCombo(["Heliod, Sun-Crowned", "Walking Ballista"], ["Infinite damage"], "Remove a counter to loop."),
            ];
        }
        else if (cards.Any(card => card.Name == "Demonic Consultation") && cards.Any(card => card.Name == "Tainted Pact"))
        {
            almostCombos =
            [
                new SpellbookAlmostCombo("Thassa's Oracle", ["Demonic Consultation", "Tainted Pact"], ["Win the game"], "Cast both."),
            ];
        }

        Dictionary<string, CutLabCardComboMembership> cardComboMembership = new(CutLabCardNames.Comparer);
        foreach (SpellbookCombo combo in completeCombos)
        {
            foreach (string cardName in combo.CardNames)
            {
                string normalizedCardName = CutLabCardNames.Normalize(cardName);
                if (!cardComboMembership.TryGetValue(normalizedCardName, out CutLabCardComboMembership? membership))
                {
                    membership = new CutLabCardComboMembership([], []);
                }

                cardComboMembership[normalizedCardName] = membership with
                {
                    CompleteCombos = membership.CompleteCombos.Concat([combo]).ToArray(),
                };
            }
        }

        foreach (SpellbookAlmostCombo combo in almostCombos)
        {
            foreach (string cardName in combo.CardsInDeck)
            {
                string normalizedCardName = CutLabCardNames.Normalize(cardName);
                if (!cardComboMembership.TryGetValue(normalizedCardName, out CutLabCardComboMembership? membership))
                {
                    membership = new CutLabCardComboMembership([], []);
                }

                cardComboMembership[normalizedCardName] = membership with
                {
                    NearCombos = membership.NearCombos.Concat([combo]).ToArray(),
                };
            }
        }

        return new CutLabAnalysisContext(
            analyzedCards,
            rolesByCardName,
            roleCounts,
            3,
            ManabaseMode.Focused,
            new CutLabClassificationContext(
                almostCombos,
                comboDataAvailable,
                categoryDataAvailable,
                new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase),
                cardComboMembership),
            cards
                .Select(card => new ScryfallCardData
                {
                    Name = card.Name,
                    TypeLine = card.TypeLine,
                    Cmc = card.Name switch
                    {
                        "Arcane Signet" => 2,
                        "Counterspell" => 2,
                        "Persistent Petitioners" => 2,
                        "Heliod, Sun-Crowned" => 3,
                        "Walking Ballista" => 4,
                        "Demonic Consultation" => 1,
                        "Tainted Pact" => 2,
                        "Round 1 Card" => 1,
                        "Helper Card" => 4,
                        "Round 2 Card" => 3,
                        "Support Card" => 4,
                        "Deferred Card" => 5,
                        _ => 1,
                    },
                })
                .ToArray());
    }

    private sealed class FakeAnalysisContextBuilder(Func<IReadOnlyList<CutLabPoolCard>, CutLabAnalysisContext> factory) : ICutLabAnalysisContextBuilder
    {
        public int BuildCalls { get; private set; }

        public bool ThrowOnBuild { get; init; }

        public Task<CutLabAnalysisContext> BuildAsync(
            IReadOnlyList<CutLabPoolCard> workingList,
            string playExperience,
            IReadOnlyList<string> commanderNames,
            IReadOnlyList<ScryfallCardData>? preResolvedCards = null,
            string? poolKey = null,
            CancellationToken cancellationToken = default)
        {
            BuildCalls++;
            if (ThrowOnBuild)
            {
                throw new Xunit.Sdk.XunitException("Analysis context builder should not run.");
            }

            return Task.FromResult(factory(workingList));
        }

        public bool TryGetCachedResolvedCards(IReadOnlyList<CutLabPoolCard> workingList, out IReadOnlyList<ScryfallCardData>? cards)
        {
            cards = null;
            return false;
        }

        public Task<CutLabPoolResolution> ResolvePoolCardsAsync(
            IReadOnlyList<CutLabPoolCard> workingList,
            IReadOnlyList<ScryfallCardData>? preResolvedCards = null,
            string? poolKey = null,
            bool failOpenOnLookupErrors = true,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new CutLabPoolResolution(factory(workingList).ResolvedCards, new Dictionary<string, string>()));

        public void PrimeResolvedCardsCache(
            IReadOnlyList<CutLabPoolCard> workingList,
            IReadOnlyList<ScryfallCardData> resolvedCards,
            IReadOnlyCollection<string>? unresolvedCardNames = null)
        {
        }

        public bool TrySeedDerivedPool(
            IReadOnlyList<CutLabPoolCard> workingList,
            IReadOnlyList<ScryfallCardData> sourceCards,
            out IReadOnlyList<ScryfallCardData>? seededCards)
        {
            seededCards = workingList
                .Select(card => sourceCards.FirstOrDefault(source => string.Equals(source.Name, card.Name, StringComparison.OrdinalIgnoreCase)))
                .Where(card => card is not null)
                .Cast<ScryfallCardData>()
                .ToArray();
            return seededCards.Count == workingList.Count;
        }
    }

    private sealed class FakeSimulationService : ICutLabSimulationService
    {
        public IReadOnlyList<CutLabRoleOverride>? RoleOverrides { get; private set; }

        public List<CutLabSimRoles?> SnapshotRoles { get; } = [];
        public List<CutLabSimRoles?> DeltaRoles { get; } = [];

        public int ComputeProposalDeltasCalls { get; private set; }

        public bool ThrowOnComputeProposalDeltas { get; init; }

        public Task<CutLabSimulationResult> BuildSnapshotResult(
            IReadOnlyList<CutLabPoolCard> workingList,
            string? playExperience,
            int? trialsOverride = ICutLabSimulationService.InLoopTrials,
            string? poolKey = null,
            CutLabGoalSettings? goals = null,
            IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
            CutLabSimRoles? simRoles = null,
            CancellationToken cancellationToken = default)
        {
            RoleOverrides = roleOverrides;
            SnapshotRoles.Add(simRoles);
            return Task.FromResult(new CutLabSimulationResult());
        }

        public Task<CutLabMetricSnapshot> BuildSnapshot(
            IReadOnlyList<CutLabPoolCard> workingList,
            string? playExperience,
            int? trialsOverride = ICutLabSimulationService.InLoopTrials,
            string? poolKey = null,
            CutLabGoalSettings? goals = null,
            IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
            CutLabSimRoles? simRoles = null,
            CancellationToken cancellationToken = default)
        {
            RoleOverrides = roleOverrides;
            return Task.FromResult(new CutLabMetricSnapshot());
        }

        public Task<CutLabProposalDeltas> ComputeProposalDeltas(
            IReadOnlyList<CutLabPoolCard> currentWorkingList,
            string candidateCardName,
            string? playExperience,
            int? trialsOverride = ICutLabSimulationService.InLoopTrials,
            string? poolKey = null,
            CutLabGoalSettings? goals = null,
            IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
            CutLabSimRoles? simRoles = null,
            CancellationToken cancellationToken = default)
        {
            RoleOverrides = roleOverrides;
            DeltaRoles.Add(simRoles);
            ComputeProposalDeltasCalls++;
            if (ThrowOnComputeProposalDeltas)
            {
                throw new Xunit.Sdk.XunitException("Simulation service should not run.");
            }

            return Task.FromResult(new CutLabProposalDeltas
            {
                CardName = candidateCardName,
                ChangedFamilyCount = 1,
                Deltas =
                [
                    new CutLabMetricDelta
                    {
                        Kind = CutLabMetricKind.CommanderByTurn,
                        Family = CutLabMetricFamily.CategoryByTurn,
                        Label = $"Commander by turn {goals?.CommanderByTurn ?? CutLabGoalDefaults.CommanderByTurn}",
                        Before = goals?.CommanderByTurn ?? CutLabGoalDefaults.CommanderByTurn,
                        After = (goals?.CommanderByTurn ?? CutLabGoalDefaults.CommanderByTurn) - 2,
                        Delta = -2,
                        Unit = CutLabMetricUnit.Percent,
                        Direction = CutLabMetricDirection.Down,
                        IsMeaningful = true,
                    },
                ],
            });
        }
    }
}
