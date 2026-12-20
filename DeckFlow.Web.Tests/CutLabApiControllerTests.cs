using System.Reflection;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Controllers.Api;
using DeckFlow.Web.Infrastructure;
using DeckFlow.Web.Models;
using DeckFlow.Web.Models.Api;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Tests for <see cref="CutLabApiController"/> covering same-origin, rebuild, and response-shaping behavior.</summary>
public sealed class CutLabApiControllerTests
{
    [Fact]
    public async Task PlanApply_CheckedThemeBelowSample_ReturnsThinThemeDataNote()
    {
        FakeEdhrecCommanderThemeService themeService = new()
        {
            ThemesResult = new EdhrecThemeResult([new CutLabCommanderTheme { Slug = "theme-a", DeckCount = 2 }], false),
        };
        CutLabApiController controller = CreateController(
            new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()),
            new FakeSimulationService(),
            new TrackingPatchBuilder(),
            themeService: themeService);
        CutLabState baseState = CreateState();
        CutLabState state = baseState with
        {
            Intent = baseState.Intent with
            {
                PlanProfile = new CutLabPlanProfile { CommanderThemes = [new CutLabCommanderTheme { Slug = "theme-a" }] },
            },
        };

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(
            new CutLabPlanApplyApiRequest { CutLabStateJson = CutLabStateSerializer.Serialize(state) },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabPlanApplyApiResponse body = Assert.IsType<CutLabPlanApplyApiResponse>(ok.Value);
        Assert.Equal(["theme-a"], body.AppliedThemes);
        Assert.Equal("Theme data too thin (2 decks) — using structural cuts.", body.ThinThemeDataNote);
    }

    [Fact]
    public async Task PlanApply_CheckedThemeAtSample_ReturnsNullThinThemeDataNote()
    {
        FakeEdhrecCommanderThemeService themeService = new()
        {
            ThemesResult = new EdhrecThemeResult([new CutLabCommanderTheme { Slug = "theme-a", DeckCount = 20 }], false),
        };
        CutLabApiController controller = CreateController(
            new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()),
            new FakeSimulationService(),
            new TrackingPatchBuilder(),
            themeService: themeService);
        CutLabState baseState = CreateState();
        CutLabState state = baseState with
        {
            Intent = baseState.Intent with
            {
                PlanProfile = new CutLabPlanProfile { CommanderThemes = [new CutLabCommanderTheme { Slug = "theme-a" }] },
            },
        };

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(
            new CutLabPlanApplyApiRequest { CutLabStateJson = CutLabStateSerializer.Serialize(state) },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabPlanApplyApiResponse body = Assert.IsType<CutLabPlanApplyApiResponse>(ok.Value);
        Assert.Equal(["theme-a"], body.AppliedThemes);
        Assert.Null(body.ThinThemeDataNote);
    }

    [Fact]
    public void TryBuildAfterPreResolvedCards_ReturnContract_IsNonNullable()
    {
        var method = typeof(CutLabApiController).GetMethod("TryBuildAfterPreResolvedCards",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(method);
        Assert.Equal(System.Reflection.NullabilityState.NotNull,
            new System.Reflection.NullabilityInfoContext().Create(method.ReturnParameter).ReadState);
    }

    [Fact]
    public async Task PostDecideAsync_RoleOverride_EffectiveRoleDeterminesFloorWarning()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true),
                Card("Arcane Signet", quantity: 1),
                Card("Basic Filler", quantity: 99, isLocked: true),
            ],
            roleFloors: []) with
        {
            RoleOverrides = [new CutLabRoleOverride { Name = "Arcane Signet", Removed = ["ramp"], Added = ["draw"] }],
        };
        FakeAnalysisContextBuilder builder = new(workingList => CreateAnalysisContext(workingList));
        FakeSimulationService simulation = new();
        ICutLabFloorResolver floorResolver = new CutLabFloorResolver(null, null, null, null);
        CutLabApiController controller = CreateController(builder, simulation, floorResolver: floorResolver);

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
                CardName = "Arcane Signet",
                Decision = CutLabDecideAction.Accept,
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabDecideApiResponse payload = Assert.IsType<CutLabDecideApiResponse>(ok.Value);
        CutLabDecideFloorWarningDto warning = Assert.Single(payload.Patch.FloorWarnings);
        Assert.Equal("draw", warning.Role);
        Assert.True(warning.Floor > 0);
    }

    [Fact]
    public void PostDecideAsync_UsesCutLabFeatureFlagGate()
    {
        MethodInfo? method = typeof(CutLabApiController).GetMethod(nameof(CutLabApiController.PostDecideAsync), BindingFlags.Public | BindingFlags.Instance);

        Assert.NotNull(method);
        FeatureFlagGateAttribute? gate = method!.GetCustomAttribute<FeatureFlagGateAttribute>();
        Assert.NotNull(gate);
        Assert.Equal("tool.cut-lab.enabled", gate!.Key);
    }

    [Fact]
    public void DetermineRoundKey_InfrastructureQueueItem_ResolvesInfrastructureRound()
    {
        MethodInfo? method = typeof(CutLabApiController).GetMethod("DetermineRoundKey", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);

        CutLabRoundQueueItem infrastructureItem = new("Sol Ring", CutLabCutRoundEngine.InfrastructureKey, CutLabCutRoundEngine.InfrastructureLabel, 0, [], false);
        CutLabRoundQueueItem otherItem = new("Other Card", CutLabCutRoundEngine.Round2Key, CutLabCutRoundEngine.Round2Label, 1, [], false);
        CutLabRoundPlan plan = new()
        {
            Queue = [otherItem, infrastructureItem],
            NextProposal = otherItem,
            CardsRemainingToTarget = 1,
        };

        string roundKey = Assert.IsType<string>(method!.Invoke(null,
        [
            new CutLabState(),
            new CutLabDecideApiRequest
            {
                CardName = "Sol Ring",
                Decision = CutLabDecideAction.Accept,
            },
            plan,
        ]));

        Assert.Equal(CutLabCutRoundEngine.InfrastructureKey, roundKey);
    }

    [Fact]
    public void Constructor_ThrowsArgumentNullException_WhenPatchBuilderIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => new CutLabApiController(
            new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()),
            new PassThroughFloorResolver(),
            null!,
            new FakeCutLabWhatifService(),
            new FakeFeatureFlagCache(new Dictionary<string, bool>
            {
                [CutLabStructuralFindings.FunctionalTwinsFlagKey] = false,
            }),
            NullLogger<CutLabApiController>.Instance,
            new CutLabRoleEditService(new FakeSimulationService(), NullLogger<CutLabRoleEditService>.Instance)));
    }

    [Fact]
    public void Constructor_ThrowsArgumentNullException_WhenFeatureFlagCacheIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => new CutLabApiController(
            new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()),
            new PassThroughFloorResolver(),
            new TrackingPatchBuilder(),
            new FakeCutLabWhatifService(),
            null!,
            NullLogger<CutLabApiController>.Instance,
            new CutLabRoleEditService(new FakeSimulationService(), NullLogger<CutLabRoleEditService>.Instance)));
    }

    [Fact]
    public async Task PostDecideAsync_ReturnsForbidden_WhenOriginIsCrossSite()
    {
        FakeAnalysisContextBuilder builder = new(_ => CreateAnalysisContext());
        FakeSimulationService simulation = new();
        CutLabApiController controller = CreateController(builder, simulation, sameOrigin: false);

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
                CardName = "Arcane Signet",
                Decision = CutLabDecideAction.Accept,
            },
            CancellationToken.None);

        ObjectResult forbidden = Assert.IsType<ObjectResult>(response.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
        Assert.Equal(0, builder.BuildCalls);
        Assert.Equal(0, simulation.DeltaCalls);
    }

    [Theory]
    [InlineData("", "Arcane Signet")]
    [InlineData("{\"pool\":[]}", "")]
    public async Task PostDecideAsync_ReturnsBadRequest_WhenRequiredBodyFieldsMissing(string stateJson, string cardName)
    {
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService());

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = stateJson,
                CardName = cardName,
                Decision = CutLabDecideAction.Accept,
            },
            CancellationToken.None);

        BadRequestObjectResult badRequest = Assert.IsType<BadRequestObjectResult>(response.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
    }

    [Fact]
    public async Task PostDecideAsync_ReturnsBadRequest_WhenPostedStateIsGarbage()
    {
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService());

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = "not-json",
                CardName = "Arcane Signet",
                Decision = CutLabDecideAction.Accept,
            },
            CancellationToken.None);

        BadRequestObjectResult badRequest = Assert.IsType<BadRequestObjectResult>(response.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
    }

    [Fact]
    public async Task PostDecideAsync_EmptyPersistedRoleFloors_StillResolvesNonEmptyDefaults()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true),
                Card("Arcane Signet", quantity: 1),
                Card("Basic Filler", quantity: 99, isLocked: true),
            ],
            roleFloors: []);
        FakeAnalysisContextBuilder builder = new(workingList => CreateAnalysisContext(workingList));
        FakeSimulationService simulation = new();
        ICutLabFloorResolver floorResolver = new CutLabFloorResolver(null, null, null, null);
        CutLabApiController controller = CreateController(builder, simulation, floorResolver: floorResolver);

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
                CardName = "Arcane Signet",
                Decision = CutLabDecideAction.Accept,
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabDecideApiResponse payload = Assert.IsType<CutLabDecideApiResponse>(ok.Value);
        CutLabDecideFloorWarningDto warning = Assert.Single(payload.Patch.FloorWarnings);
        Assert.Equal("ramp", warning.Role);
        Assert.True(warning.Floor > 0);
    }

    [Fact]
    public async Task PostDecideAsync_AcceptLockedCard_ReturnsConflictWithUnlockMessage()
    {
        CutLabState state = CreateState() with
        {
            Pool = CreateState().Pool.Select(card => card.Name == "Arcane Signet" ? card with { IsLocked = true } : card).ToArray(),
        };
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)), new FakeSimulationService());

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
                CardName = "Arcane Signet",
                Decision = CutLabDecideAction.Accept,
            },
            CancellationToken.None);

        ConflictObjectResult conflict = Assert.IsType<ConflictObjectResult>(response.Result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        string payload = System.Text.Json.JsonSerializer.Serialize(conflict.Value);
        Assert.Contains("Arcane Signet", payload, StringComparison.Ordinal);
        Assert.Contains("unlock", payload, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PostDecideAsync_UndoLockedCard_ReturnsOkAndRemovesLatestSoftKeep()
    {
        CutLabState state = CreateState(decisions:
        [
            new CutLabDecision { CardName = "Arcane Signet", Kind = CutLabDecisionKind.Deferred, Round = CutLabCutRoundEngine.Round1Key, Ordinal = 1 },
        ]) with
        {
            Pool = CreateState().Pool.Select(card => card.Name == "Arcane Signet" ? card with { IsLocked = true } : card).ToArray(),
        };
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)), new FakeSimulationService());

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest { CutLabStateJson = CutLabStateSerializer.Serialize(state), CardName = "Arcane Signet", Decision = CutLabDecideAction.Undo },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabDecideApiResponse payload = Assert.IsType<CutLabDecideApiResponse>(ok.Value);
        Assert.Empty(CutLabStateSerializer.Deserialize(payload.Patch.CutLabStateJson).Decisions);
    }

    [Fact]
    public async Task PostDecideAsync_Accept_AppendsAcceptedDecisionAndRoundTripsState()
    {
        CutLabState state = CreateState();
        FakeAnalysisContextBuilder builder = new(workingList => CreateAnalysisContext(workingList));
        FakeSimulationService simulation = new();
        CutLabApiController controller = CreateController(builder, simulation);

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
                CardName = "Arcane Signet",
                Decision = CutLabDecideAction.Accept,
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabDecideApiResponse payload = Assert.IsType<CutLabDecideApiResponse>(ok.Value);
        CutLabState updated = CutLabStateSerializer.Deserialize(payload.Patch.CutLabStateJson);

        CutLabDecision accepted = Assert.Single(updated.Decisions);
        Assert.Equal(CutLabDecisionKind.Accepted, accepted.Kind);
        Assert.Equal(state.Pool.Count, updated.Pool.Count);
        Assert.Equal(state.Pool.Select(card => (card.Name, card.Quantity)), updated.Pool.Select(card => (card.Name, card.Quantity)));
        Assert.Equal(payload.Patch.CutLabStateJson, payload.CutLabStateJson);
        Assert.Equal(1, payload.CardsRemaining);
        Assert.Equal(payload.Patch.CardsRemaining, payload.CardsRemaining);
        Assert.Equal("Counterspell", payload.NextProposal.CardName);
        CutLabDecideNextProposalDto patchNextProposal = Assert.IsType<CutLabDecideNextProposalDto>(payload.Patch.NextProposal);
        Assert.Equal("Counterspell", patchNextProposal.CardName);
        Assert.Equal(payload.NextProposal, patchNextProposal);
        AssertComposedGlance(payload.Patch);
        Assert.Equal("Counterspell", payload.ProposalDeltas!.CardName);
        Assert.Equal(payload.Patch.ProposalDeltas!.CardName, payload.ProposalDeltas.CardName);
        Assert.Equal(payload.Patch.FloorWarnings, payload.FloorWarnings);
        Assert.Equal(payload.Patch.CutsMade, payload.CutsMade);
        Assert.Equal(payload.Patch.StructuralFindings, payload.StructuralFindings);
        Assert.Equal(payload.Patch.ComboDataAvailable, payload.ComboDataAvailable);
        Assert.Equal(payload.Patch.CategoryDataAvailable, payload.CategoryDataAvailable);
        Assert.Equal(1, simulation.DeltaCalls);
    }

    [Fact]
    public async Task PostDecideAsync_RebuildsContextFromDerivedWorkingList()
    {
        FakeAnalysisContextBuilder builder = new(workingList => CreateAnalysisContext(workingList));
        CutLabApiController controller = CreateController(builder, new FakeSimulationService());

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
                CardName = "Arcane Signet",
                Decision = CutLabDecideAction.Accept,
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        Assert.IsType<CutLabDecideApiResponse>(ok.Value);
        Assert.Equal(2, builder.BuildCalls);
        Assert.Equal(101, builder.LastWorkingListCount);
        Assert.DoesNotContain(builder.LastWorkingListNames, name => string.Equals(name, "Arcane Signet", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(builder.LastPreResolvedCards);
        Assert.Equal(["Commander", "Counterspell", "Basic Filler"], builder.LastPreResolvedCards.Select(card => card.Name));
    }

    [Fact]
    public async Task PostDecideAsync_ReturnsRoundBannerBodyFromServerResponse()
    {
        FakeAnalysisContextBuilder builder = new(workingList => CreateAnalysisContext(workingList));
        CutLabApiController controller = CreateController(builder, new FakeSimulationService());

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
                CardName = "Arcane Signet",
                Decision = CutLabDecideAction.Accept,
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabDecideApiResponse payload = Assert.IsType<CutLabDecideApiResponse>(ok.Value);
        Assert.Equal(
            "Everything else, ordered by smallest measurable tradeoff first.",
            payload.NextProposal.RoundBannerBody);
    }

    [Fact]
    public async Task PostDecideAsync_ReturnsFloorWarningsInSuccessBody_WhenProposalBreaksFloor()
    {
        CutLabState state = CreateState(
            roleFloors:
            [
                new CutLabRoleFloor
                {
                    Role = "ramp",
                    Floor = 1,
                    IsUserSet = true,
                },
            ]);
        FakeAnalysisContextBuilder builder = new(workingList => CreateAnalysisContext(workingList));
        CutLabApiController controller = CreateController(builder, new FakeSimulationService());

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
                CardName = "Arcane Signet",
                Decision = CutLabDecideAction.Accept,
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabDecideApiResponse payload = Assert.IsType<CutLabDecideApiResponse>(ok.Value);
        CutLabDecideFloorWarningDto warning = Assert.Single(payload.Patch.FloorWarnings);
        Assert.Equal("ramp", warning.Role);
        Assert.Contains("Arcane Signet", warning.Message);
        Assert.Equal(payload.Patch.FloorWarnings, payload.FloorWarnings);
    }

    [Fact]
    public async Task PostDecideAsync_ReturnsGroupedStructuralFindingsFromAfterState()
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
            ]);
        FakeAnalysisContextBuilder builder = new(workingList => CreateAnalysisContext(
            workingList,
            comboDataAvailable: false,
            categoryDataAvailable: false));
        CutLabApiController controller = CreateController(builder, new FakeSimulationService());

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
                CardName = "Arcane Signet",
                Decision = CutLabDecideAction.Accept,
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabDecideApiResponse payload = Assert.IsType<CutLabDecideApiResponse>(ok.Value);
        Assert.False(payload.ComboDataAvailable);
        Assert.False(payload.CategoryDataAvailable);
        CutLabDecideFindingGroupDto weakFloorGroup = Assert.Single(
            payload.StructuralFindings,
            group => group.Kind == CutLabFindingKind.WeakFloorCase);
        Assert.Equal("Weak floor cases", weakFloorGroup.Heading);
        Assert.Collection(
            weakFloorGroup.Items,
            item =>
            {
                Assert.Equal(CutLabFindingKind.WeakFloorCase, item.Kind);
                Assert.Equal("Weak floor cases", item.Heading);
                Assert.Equal("You have no ramp cards yet; the suggested floor is 1.", item.Lead);
                Assert.Empty(item.Evidence);
            },
            item =>
            {
                Assert.Equal(CutLabFindingKind.WeakFloorCase, item.Kind);
                Assert.Equal("Weak floor cases", item.Heading);
                Assert.Equal("Targeted removal is at 1 against a floor of 2 — every card in this role is effectively protected already.", item.Lead);
                Assert.Equal(["Counterspell"], item.Evidence);
            });
    }

    [Fact]
    public async Task PostDecideAsync_AutoAdvancesToNextRoundAndSecondPass()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true),
                Card("Round 1 Card", quantity: 1),
                Card("Helper Card", quantity: 1, isLocked: true),
                Card("Basic Filler", quantity: 97, isLocked: true),
                Card("Round 2 Card", quantity: 1),
                Card("Support Card", quantity: 1, isLocked: true),
                Card("Deferred Card", quantity: 1),
            ],
            decisions:
            [
                new CutLabDecision
                {
                    CardName = "Deferred Card",
                    Kind = CutLabDecisionKind.Deferred,
                    Round = CutLabCutRoundEngine.Round2Key,
                    Ordinal = 1,
                },
            ]);
        FakeAnalysisContextBuilder builder = new(workingList => CreateAnalysisContext(workingList));
        CutLabApiController controller = CreateController(builder, new FakeSimulationService());

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
                CardName = "Round 1 Card",
                Decision = CutLabDecideAction.Accept,
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabDecideApiResponse payload = Assert.IsType<CutLabDecideApiResponse>(ok.Value);
        Assert.Equal(CutLabCutRoundEngine.Round2Label, payload.NextProposal.RoundLabel);

        ActionResult<CutLabDecideApiResponse> secondResponse = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = payload.CutLabStateJson,
                CardName = "Round 2 Card",
                Decision = CutLabDecideAction.Accept,
            },
            CancellationToken.None);

        OkObjectResult secondOk = Assert.IsType<OkObjectResult>(secondResponse.Result);
        CutLabDecideApiResponse secondPayload = Assert.IsType<CutLabDecideApiResponse>(secondOk.Value);
        Assert.Equal(CutLabCutRoundEngine.SecondPassDeferredLabel, secondPayload.NextProposal.RoundLabel);
    }

    [Fact]
    public async Task PostDecideAsync_Restore_RemovesAllRecordsAndIncreasesCardsRemaining()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true),
                Card("Arcane Signet", quantity: 1),
                Card("Counterspell", quantity: 99),
            ],
            decisions:
            [
                new CutLabDecision
                {
                    CardName = "Arcane Signet",
                    Kind = CutLabDecisionKind.Deferred,
                    Round = CutLabCutRoundEngine.Round2Key,
                    Ordinal = 1,
                },
                new CutLabDecision
                {
                    CardName = "Arcane Signet",
                    Kind = CutLabDecisionKind.Rejected,
                    Round = CutLabCutRoundEngine.Round3Key,
                    Ordinal = 2,
                },
                new CutLabDecision
                {
                    CardName = "Arcane Signet",
                    Kind = CutLabDecisionKind.Accepted,
                    Round = CutLabCutRoundEngine.Round1Key,
                    Ordinal = 3,
                },
            ]);
        FakeAnalysisContextBuilder builder = new(workingList => CreateAnalysisContext(workingList));
        builder.SeedCachedResolvedCards(state.Pool);
        CutLabApiController controller = CreateController(builder, new FakeSimulationService());

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
                CardName = "Arcane Signet",
                Decision = CutLabDecideAction.Restore,
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabDecideApiResponse payload = Assert.IsType<CutLabDecideApiResponse>(ok.Value);
        CutLabState updated = CutLabStateSerializer.Deserialize(payload.CutLabStateJson);
        Assert.DoesNotContain(updated.Decisions, decision => string.Equals(decision.CardName, "Arcane Signet", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1, payload.CardsRemaining);
        Assert.NotNull(builder.LastPreResolvedCards);
        Assert.Equal(["Commander", "Arcane Signet", "Counterspell"], builder.LastPreResolvedCards.Select(card => card.Name));
    }

    [Fact]
    public async Task PostDecideAsync_CheckedThemesAvailable_StoresFlagOnDecision()
    {
        CutLabApiController controller = CreateController(
            new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()),
            new FakeSimulationService(),
            planAffinityFactory: new PerCardPlanAffinityFactory(true));

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
                CardName = "Arcane Signet",
                Decision = CutLabDecideAction.Accept,
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabDecideApiResponse payload = Assert.IsType<CutLabDecideApiResponse>(ok.Value);
        CutLabState state = CutLabStateSerializer.Deserialize(payload.Patch.CutLabStateJson);
        Assert.True(Assert.Single(state.Decisions).CheckedCommanderThemesAvailable);
    }

    [Fact]
    public async Task PostDecideAsync_Restore_RebuildsPlanAffinitiesForRestoredCard()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true),
                Card("Arcane Signet", quantity: 1),
                Card("Counterspell", quantity: 99),
            ],
            decisions:
            [
                new CutLabDecision
                {
                    CardName = "Arcane Signet",
                    Kind = CutLabDecisionKind.Deferred,
                    Round = CutLabCutRoundEngine.Round2Key,
                    Ordinal = 1,
                },
                new CutLabDecision
                {
                    CardName = "Arcane Signet",
                    Kind = CutLabDecisionKind.Rejected,
                    Round = CutLabCutRoundEngine.Round3Key,
                    Ordinal = 2,
                },
                new CutLabDecision
                {
                    CardName = "Arcane Signet",
                    Kind = CutLabDecisionKind.Accepted,
                    Round = CutLabCutRoundEngine.Round1Key,
                    Ordinal = 3,
                },
        ]);
        state = state with
        {
            Pool = [.. state.Pool, Card("Package A", 1), Card("Package B", 1), Card("Package C", 1), Card("Package D", 1)],
        };
        FakeAnalysisContextBuilder builder = new(workingList => CreateAnalysisContext(workingList));
        builder.SeedCachedResolvedCards(state.Pool);
        PerCardPlanAffinityFactory planAffinityFactory = new(includeOffPlanPackage: true);
        CutLabUiPatchBuilder patchBuilder = new(builder, new FakeSimulationService(), new PassThroughFloorResolver(), planAffinityFactory);
        CutLabApiController controller = CreateController(
            builder,
            new FakeSimulationService(),
            patchBuilder,
            planAffinityFactory: planAffinityFactory);

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
                CardName = "Arcane Signet",
                Decision = CutLabDecideAction.Restore,
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabDecideApiResponse payload = Assert.IsType<CutLabDecideApiResponse>(ok.Value);
        Assert.Contains(payload.Patch.StructuralFindings, group => group.Kind == CutLabFindingKind.StrandedOffPlanPackage);
        Assert.NotNull(planAffinityFactory.LastAffinities);
        Assert.Contains("Arcane Signet", planAffinityFactory.LastAnalyzedCardNames);
        CutLabPlanAffinity affinity = Assert.Single(planAffinityFactory.LastAffinities, pair => pair.Key == "Arcane Signet").Value;
        Assert.True(affinity.IsOnPlan);
        Assert.Equal(2, affinity.Score);
    }

    [Fact]
    public async Task PostRestartRoundsAsync_RemovesRejectedOrDeferredDecisionsFromAllFourRounds()
    {
        CutLabState state = CreateState(
            decisions:
            [
                new CutLabDecision
                {
                    CardName = "Round 1 Rejected",
                    Kind = CutLabDecisionKind.Rejected,
                    Round = CutLabCutRoundEngine.Round1Key,
                    Ordinal = 1,
                },
                new CutLabDecision
                {
                    CardName = "Round 2 Deferred",
                    Kind = CutLabDecisionKind.Deferred,
                    Round = CutLabCutRoundEngine.Round2Key,
                    Ordinal = 2,
                },
                new CutLabDecision
                {
                    CardName = "Round 1 Accepted",
                    Kind = CutLabDecisionKind.Accepted,
                    Round = CutLabCutRoundEngine.Round1Key,
                    Ordinal = 3,
                },
                new CutLabDecision
                {
                    CardName = "Round 3 Rejected",
                    Kind = CutLabDecisionKind.Rejected,
                    Round = CutLabCutRoundEngine.Round3Key,
                    Ordinal = 4,
                },
                new CutLabDecision
                {
                    CardName = "Round 4 Rejected",
                    Kind = CutLabDecisionKind.Rejected,
                    Round = CutLabCutRoundEngine.InfrastructureKey,
                    Ordinal = 9,
                },
                new CutLabDecision
                {
                    CardName = "Second Pass Deferred",
                    Kind = CutLabDecisionKind.Deferred,
                    Round = CutLabCutRoundEngine.SecondPassDeferredKey,
                    Ordinal = 5,
                },
                new CutLabDecision
                {
                    CardName = "Second Pass Rejected",
                    Kind = CutLabDecisionKind.Rejected,
                    Round = CutLabCutRoundEngine.SecondPassRejectedKey,
                    Ordinal = 6,
                },
                new CutLabDecision
                {
                    CardName = "Whatif Deferred",
                    Kind = CutLabDecisionKind.Deferred,
                    Round = CutLabCutRoundEngine.WhatifSwapKey,
                    Ordinal = 7,
                },
            ]);
        FakeAnalysisContextBuilder builder = new(workingList => CreateAnalysisContext(workingList));
        CutLabApiController controller = CreateController(builder, new FakeSimulationService());

        ActionResult<CutLabDecideApiResponse> response = await controller.PostRestartRoundsAsync(
            new CutLabRestartRoundsApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabDecideApiResponse payload = Assert.IsType<CutLabDecideApiResponse>(ok.Value);
        CutLabState updated = CutLabStateSerializer.Deserialize(payload.CutLabStateJson);

        Assert.DoesNotContain(updated.Decisions, decision => decision.CardName == "Round 1 Rejected");
        Assert.DoesNotContain(updated.Decisions, decision => decision.CardName == "Round 2 Deferred");
        Assert.Contains(updated.Decisions, decision => decision.CardName == "Round 1 Accepted" && decision.Kind == CutLabDecisionKind.Accepted);
        Assert.DoesNotContain(updated.Decisions, decision => decision.CardName == "Round 3 Rejected");
        Assert.DoesNotContain(updated.Decisions, decision => decision.CardName == "Round 4 Rejected");
        Assert.Contains(updated.Decisions, decision => decision.CardName == "Second Pass Deferred" && decision.Round == CutLabCutRoundEngine.SecondPassDeferredKey);
        Assert.DoesNotContain(updated.Decisions, decision => decision.CardName == "Second Pass Rejected" && decision.Round == CutLabCutRoundEngine.SecondPassRejectedKey);
        Assert.Contains(updated.Decisions, decision => decision.CardName == "Whatif Deferred" && decision.Round == CutLabCutRoundEngine.WhatifSwapKey);
    }

    [Theory]
    [InlineData(CutLabCutRoundEngine.SecondPassDeferredKey)]
    [InlineData(CutLabCutRoundEngine.SecondPassRejectedKey)]
    public async Task PostRestartRoundsAsync_SecondPassRejectedCard_IsProposedAgain(string roundKey)
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true),
                Card("Basic Filler", quantity: 99, isLocked: true),
                Card("Rejected Card", quantity: 1),
            ],
            decisions:
            [
                new CutLabDecision
                {
                    CardName = "Rejected Card",
                    Kind = CutLabDecisionKind.Rejected,
                    Round = roundKey,
                    Ordinal = 1,
                },
            ]);
        FakeAnalysisContextBuilder builder = new(workingList => CreateAnalysisContext(workingList));
        CutLabApiController controller = CreateController(builder, new FakeSimulationService());

        ActionResult<CutLabDecideApiResponse> response = await controller.PostRestartRoundsAsync(
            new CutLabRestartRoundsApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabDecideApiResponse payload = Assert.IsType<CutLabDecideApiResponse>(ok.Value);
        Assert.Equal("Rejected Card", payload.NextProposal.CardName);
    }

    [Fact]
    public async Task PostDecideAsync_ReturnsDeltaDtosWithoutVerdictCopy()
    {
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)), new FakeSimulationService());

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
                CardName = "Arcane Signet",
                Decision = CutLabDecideAction.Accept,
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabDecideApiResponse payload = Assert.IsType<CutLabDecideApiResponse>(ok.Value);
        CutLabDecideMetricDeltaDto delta = Assert.Single(payload.ProposalDeltas!.Deltas);
        Assert.Equal(CutLabMetricKind.CommanderByTurn, delta.Kind);
        Assert.Equal("Commander by turn 3", delta.Label);
        Assert.Equal(CutLabMetricDirection.Down, delta.Direction);
    }

    [Fact]
    public async Task PostDecideAsync_UsesStateGoalsForProposalDeltas()
    {
        CutLabState state = CreateState() with
        {
            Goals = new CutLabGoalSettings
            {
                CommanderByTurn = 9,
            },
        };
        FakeSimulationService simulation = new();
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)), simulation);

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
                CardName = "Arcane Signet",
                Decision = CutLabDecideAction.Accept,
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabDecideApiResponse payload = Assert.IsType<CutLabDecideApiResponse>(ok.Value);
        CutLabDecideMetricDeltaDto delta = Assert.Single(payload.ProposalDeltas!.Deltas);
        Assert.Equal("Commander by turn 9", delta.Label);
    }

    [Fact]
    public async Task PostAdjustAsync_ReturnsForbidden_WhenOriginIsCrossSite()
    {
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)), new FakeSimulationService(), sameOrigin: false);

        ActionResult<CutLabAdjustApiResponse> response = await controller.PostAdjustAsync(
            new CutLabAdjustApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
                CardName = "Island",
                Delta = 2,
                IsAddedBasic = true,
            },
            CancellationToken.None);

        ObjectResult forbidden = Assert.IsType<ObjectResult>(response.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task PostAdjustAsync_AddBasic_ReturnsUpdatedStateAndCardsRemaining()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true),
                Card("Arcane Signet", quantity: 1),
                Card("Counterspell", quantity: 96, isLocked: true),
            ]);
        var simulation = new FakeSimulationService { LandCounts = (2, 36) };
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)), simulation);

        ActionResult<CutLabAdjustApiResponse> response = await controller.PostAdjustAsync(
            new CutLabAdjustApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
                CardName = "Island",
                Delta = 2,
                IsAddedBasic = true,
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabAdjustApiResponse payload = Assert.IsType<CutLabAdjustApiResponse>(ok.Value);
        CutLabState updated = CutLabStateSerializer.Deserialize(payload.Patch.CutLabStateJson);
        CutLabQuantityAdjustment adjustment = Assert.Single(updated.QuantityAdjustments);
        Assert.Equal("Island", adjustment.Name);
        Assert.Equal(2, adjustment.Delta);
        Assert.True(adjustment.IsAddedBasic);
        Assert.Equal(payload.Patch.CutLabStateJson, payload.CutLabStateJson);
        Assert.Equal(0, payload.CardsRemaining);
        Assert.Equal(payload.Patch.CardsRemaining, payload.CardsRemaining);
        Assert.Equal(100, payload.Patch.CurrentCount);
        Assert.Equal("Lands: 2/36 (6%) as your pool stands now (100 cards).", payload.Patch.LandsSummary);
        Assert.True(payload.Patch.CanBuildExport);
        CutLabQuantityTunerRowDto islandRow = Assert.Single(payload.Patch.QuantityTuners, row => row.CardName == "Island");
        Assert.Equal(2, islandRow.CurrentQuantity);
        Assert.Equal(150, islandRow.LegalMax);
        Assert.False(islandRow.RemoveDisabled);
        Assert.False(islandRow.AddDisabled);
        Assert.True(islandRow.IsAddedBasic);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostAdjustAsync_CardResolutionFails_AppliesAdjustmentWithUnavailableLandsSummary(bool throws)
    {
        CutLabState state = CreateState(pool: [Card("Commander", quantity: 1, isCommander: true, isLocked: true)]);
        var resolver = new CutLabSimulationServiceTests.FakeResolver([])
        {
            LookupFailure = throws ? new HttpRequestException("Scryfall unavailable") : null,
        };
        var simulation = new CutLabSimulationService(
            new CutLabResolvedCardCache(),
            new CutLabDeltaCache(),
            resolver,
            NullLogger<CutLabSimulationService>.Instance);
        var builder = new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList));
        CutLabApiController controller = CreateController(builder, simulation);

        ActionResult<CutLabAdjustApiResponse> response = await controller.PostAdjustAsync(
            new CutLabAdjustApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
                CardName = "Island",
                Delta = 1,
                IsAddedBasic = true,
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabAdjustApiResponse payload = Assert.IsType<CutLabAdjustApiResponse>(ok.Value);
        CutLabState updated = CutLabStateSerializer.Deserialize(payload.CutLabStateJson);
        Assert.Equal(1, Assert.Single(updated.QuantityAdjustments).Delta);
        Assert.Equal("Lands summary unavailable.", payload.Patch.LandsSummary);
        Assert.True(resolver.CollectionCalls + resolver.ResolveSingleCalls > 0);
    }

    [Fact]
    public async Task PostAdjustAsync_SingletonIncrease_ReturnsBadRequest()
    {
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)), new FakeSimulationService());

        ActionResult<CutLabAdjustApiResponse> response = await controller.PostAdjustAsync(
            new CutLabAdjustApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
                CardName = "Arcane Signet",
                Delta = 1,
                IsAddedBasic = false,
            },
            CancellationToken.None);

        BadRequestObjectResult badRequest = Assert.IsType<BadRequestObjectResult>(response.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
        string? message = badRequest.Value?.GetType().GetProperty("Message")?.GetValue(badRequest.Value) as string;
        Assert.Equal(CutLabMessages.NoChangeMessage, message);
    }

    [Fact]
    public async Task PostAdjustAsync_IntMaxValueDelta_ReturnsBoundedCardsRemaining()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true),
                Card("Counterspell", quantity: 97, isLocked: true),
            ]);
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)), new FakeSimulationService());

        ActionResult<CutLabAdjustApiResponse> response = await controller.PostAdjustAsync(
            new CutLabAdjustApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
                CardName = "Island",
                Delta = int.MaxValue,
                IsAddedBasic = true,
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabAdjustApiResponse payload = Assert.IsType<CutLabAdjustApiResponse>(ok.Value);
        Assert.Equal(148, payload.CardsRemaining);
        Assert.Equal(payload.Patch.CardsRemaining, payload.CardsRemaining);
    }

    [Fact]
    public async Task PostWhatifAsync_WhenValidationRejectsLockedCardOut_ReturnsBadRequestNoChange()
    {
        FakeCutLabWhatifService whatifService = new()
        {
            TryValidateSwapHandler = (CutLabState _, string _, string _, out string? error) =>
            {
                error = CutLabMessages.NoChangeMessage;
                return false;
            },
        };
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)), new FakeSimulationService(), whatifService: whatifService);

        ActionResult<CutLabWhatifApiResponse> response = await controller.PostWhatifAsync(
            new CutLabWhatifApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
                CardOut = "Locked Working Card",
                CardIn = "Cut Card",
            },
            CancellationToken.None);

        BadRequestObjectResult badRequest = Assert.IsType<BadRequestObjectResult>(response.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
        string? message = badRequest.Value?.GetType().GetProperty("Message")?.GetValue(badRequest.Value) as string;
        Assert.Equal(CutLabMessages.NoChangeMessage, message);
    }

    [Fact]
    public async Task PostWhatifAsync_WhenValidationRejectsCommanderCardOut_ReturnsBadRequestNoChange()
    {
        FakeCutLabWhatifService whatifService = new()
        {
            TryValidateSwapHandler = (CutLabState _, string _, string _, out string? error) =>
            {
                error = CutLabMessages.NoChangeMessage;
                return false;
            },
        };
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)), new FakeSimulationService(), whatifService: whatifService);

        ActionResult<CutLabWhatifApiResponse> response = await controller.PostWhatifAsync(
            new CutLabWhatifApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
                CardOut = "Commander",
                CardIn = "Counterspell",
            },
            CancellationToken.None);

        BadRequestObjectResult badRequest = Assert.IsType<BadRequestObjectResult>(response.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
        string? message = badRequest.Value?.GetType().GetProperty("Message")?.GetValue(badRequest.Value) as string;
        Assert.Equal(CutLabMessages.NoChangeMessage, message);
    }

    [Fact]
    public async Task PostWhatifCommitAsync_ProvenEquivalenceEnabled_ForwardsFlagToPatchBuilder()
    {
        FakeCutLabWhatifService whatifService = new()
        {
            CommitResultFactory = (state, cardOut, cardIn) => new CutLabWhatifCommitResult
            {
                Applied = true,
                State = state,
                CardOut = cardOut,
                CardIn = cardIn,
            },
        };
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(
            new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)),
            new FakeSimulationService(),
            patchBuilder,
            whatifService: whatifService,
            featureFlags: EnabledProvenEquivalenceFlag());

        ActionResult<CutLabWhatifApiResponse> response = await controller.PostWhatifCommitAsync(
            new CutLabWhatifApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
                CardOut = "Arcane Signet",
                CardIn = "Counterspell",
            },
            CancellationToken.None);

        Assert.IsType<OkObjectResult>(response.Result);
        Assert.True(patchBuilder.LastProvenEquivalenceEnabled);
    }

    [Fact]
    public async Task PostWhatifCommitAsync_WhenServiceApplies_BuildsPatchFromCommittedState()
    {
        CutLabState state = CreateState(
            pool:
            [
                Card("Commander", quantity: 1, isCommander: true, isLocked: true),
                Card("Cut Card", quantity: 1),
                Card("Basic Filler", quantity: 97, isLocked: true),
                Card("Working Card", quantity: 1),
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
        CutLabState committedState = state with
        {
            Decisions =
            [
                new CutLabDecision
                {
                    CardName = "Working Card",
                    Kind = CutLabDecisionKind.Accepted,
                    Round = CutLabCutRoundEngine.WhatifSwapKey,
                    Ordinal = 2,
                },
            ],
        };
        FakeCutLabWhatifService whatifService = new()
        {
            CommitResultFactory = (_, cardOut, cardIn) => new CutLabWhatifCommitResult
            {
                Applied = true,
                State = committedState,
                CardOut = cardOut,
                CardIn = cardIn,
            },
        };
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(
            new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)),
            new FakeSimulationService(),
            patchBuilder,
            whatifService: whatifService);

        ActionResult<CutLabWhatifApiResponse> response = await controller.PostWhatifCommitAsync(
            new CutLabWhatifApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
                CardOut = "Working Card",
                CardIn = "Cut Card",
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabWhatifApiResponse payload = Assert.IsType<CutLabWhatifApiResponse>(ok.Value);
        Assert.Equal(committedState, patchBuilder.LastState);
        Assert.NotNull(payload.Patch);
        Assert.Equal(payload.Patch!.CutLabStateJson, payload.CutLabStateJson);
        Assert.Contains("Cut Card", payload.Patch.WhatifCardInOptions);
        Assert.Equal("Working Card", payload.CardOut);
        Assert.Equal("Cut Card", payload.CardIn);
    }

    [Fact]
    public async Task PostWhatifCommitAsync_WhenPatchHasProposalDeltas_ComposesTheProposalGlanceLine()
    {
        CutLabState state = CreateState();
        CutLabApiController controller = CreateController(
            new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)),
            new FakeSimulationService(),
            whatifService: new FakeCutLabWhatifService
            {
                CommitResultFactory = (_, cardOut, cardIn) => new CutLabWhatifCommitResult
                {
                    Applied = true,
                    State = state,
                    CardOut = cardOut,
                    CardIn = cardIn,
                },
            });

        ActionResult<CutLabWhatifApiResponse> response = await controller.PostWhatifCommitAsync(
            new CutLabWhatifApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
                CardOut = "Working Card",
                CardIn = "Cut Card",
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabWhatifApiResponse payload = Assert.IsType<CutLabWhatifApiResponse>(ok.Value);
        CutLabDecideNextProposalDto nextProposal = Assert.IsType<CutLabDecideNextProposalDto>(payload.Patch!.NextProposal);
        string glanceLine = nextProposal.GlanceLine;
        Assert.False(string.IsNullOrWhiteSpace(glanceLine));
        AssertComposedGlance(payload.Patch);
    }

    [Fact]
    public async Task PostWhatifCommitAsync_WhenPatchHasNoProposalDeltas_UsesNoChangeGlanceLine()
    {
        CutLabState state = CreateState(pool: [Card("Commander", isCommander: true, isLocked: true), Card("Basic Filler", quantity: 99, isLocked: true)]);
        CutLabApiController controller = CreateController(
            new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)),
            new FakeSimulationService(),
            whatifService: new FakeCutLabWhatifService
            {
                CommitResultFactory = (_, cardOut, cardIn) => new CutLabWhatifCommitResult
                {
                    Applied = true,
                    State = state,
                    CardOut = cardOut,
                    CardIn = cardIn,
                },
            });

        ActionResult<CutLabWhatifApiResponse> response = await controller.PostWhatifCommitAsync(
            new CutLabWhatifApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
                CardOut = "Working Card",
                CardIn = "Cut Card",
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabWhatifApiResponse payload = Assert.IsType<CutLabWhatifApiResponse>(ok.Value);
        CutLabDecideNextProposalDto nextProposal = Assert.IsType<CutLabDecideNextProposalDto>(payload.Patch!.NextProposal);
        Assert.True(nextProposal.IsTerminal);
        Assert.Null(payload.Patch.ProposalDeltas);
        Assert.Equal(CutLabMessages.NoChangeMessage, nextProposal.GlanceLine);
    }

    [Fact]
    public async Task PostWhatifCommitAsync_WhenServiceReturnsNotApplied_ReturnsBadRequestWithMessage()
    {
        FakeCutLabWhatifService whatifService = new()
        {
            CommitResultFactory = (state, _, _) => new CutLabWhatifCommitResult
            {
                Applied = false,
                State = state,
                ErrorMessage = CutLabMessages.NoChangeMessage,
            },
        };
        CutLabApiController controller = CreateController(
            new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)),
            new FakeSimulationService(),
            whatifService: whatifService);

        ActionResult<CutLabWhatifApiResponse> response = await controller.PostWhatifCommitAsync(
            new CutLabWhatifApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
                CardOut = "Arcane Signet",
                CardIn = "Counterspell",
            },
            CancellationToken.None);

        BadRequestObjectResult badRequest = Assert.IsType<BadRequestObjectResult>(response.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
        string? message = badRequest.Value?.GetType().GetProperty("Message")?.GetValue(badRequest.Value) as string;
        Assert.Equal(CutLabMessages.NoChangeMessage, message);
    }

    [Fact]
    public async Task PostWhatifCommitAsync_WhenPatchBuilderThrows_PropagatesAndDoesNotReturnGenericNoChange()
    {
        FakeCutLabWhatifService whatifService = new()
        {
            CommitResultFactory = (state, cardOut, cardIn) => new CutLabWhatifCommitResult
            {
                Applied = true,
                State = state,
                CardOut = cardOut,
                CardIn = cardIn,
            },
        };
        ThrowingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(
            new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)),
            new FakeSimulationService(),
            patchBuilder,
            whatifService: whatifService);

        await Assert.ThrowsAsync<InvalidOperationException>(() => controller.PostWhatifCommitAsync(
            new CutLabWhatifApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
                CardOut = "Arcane Signet",
                CardIn = "Counterspell",
            },
            CancellationToken.None));
    }

    [Fact]
    public void PostPlanApplyAsync_UsesCutLabFeatureFlagGate()
    {
        MethodInfo? method = typeof(CutLabApiController).GetMethod(nameof(CutLabApiController.PostPlanApplyAsync), BindingFlags.Public | BindingFlags.Instance);

        Assert.NotNull(method);
        FeatureFlagGateAttribute? gate = method!.GetCustomAttribute<FeatureFlagGateAttribute>();
        Assert.NotNull(gate);
        Assert.Equal("tool.cut-lab.enabled", gate!.Key);
    }

    [Fact]
    public async Task PostPlanApplyAsync_ReturnsForbidden_WhenOriginIsCrossSite()
    {
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(
            new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()),
            new FakeSimulationService(),
            patchBuilder,
            sameOrigin: false);

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(
            new CutLabPlanApplyApiRequest { CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()) },
            CancellationToken.None);

        ObjectResult forbidden = Assert.IsType<ObjectResult>(response.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
        Assert.Null(patchBuilder.LastState);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task PostPlanApplyAsync_ReturnsBadRequest_WhenStateJsonMissing(string stateJson)
    {
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService());

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(
            new CutLabPlanApplyApiRequest { CutLabStateJson = stateJson },
            CancellationToken.None);

        BadRequestObjectResult badRequest = Assert.IsType<BadRequestObjectResult>(response.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
    }

    [Fact]
    public async Task PostPlanApplyAsync_ReturnsBadRequest_WhenPostedStateIsGarbage()
    {
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService());

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(
            new CutLabPlanApplyApiRequest { CutLabStateJson = "{not json" },
            CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(response.Result);
    }

    [Fact]
    public async Task PostPlanApplyAsync_ReturnsBadRequest_WhenPoolIsEmpty()
    {
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService());
        CutLabState emptyPoolState = CreateState(pool: []);

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(
            new CutLabPlanApplyApiRequest { CutLabStateJson = CutLabStateSerializer.Serialize(emptyPoolState) },
            CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(response.Result);
    }

    [Fact]
    public async Task PostPlanApplyAsync_ProvenEquivalenceEnabled_ForwardsFlagToPatchBuilder()
    {
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(
            new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)),
            new FakeSimulationService(),
            patchBuilder,
            featureFlags: EnabledProvenEquivalenceFlag());

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(
            new CutLabPlanApplyApiRequest { CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()) },
            CancellationToken.None);

        Assert.IsType<OkObjectResult>(response.Result);
        Assert.True(patchBuilder.LastProvenEquivalenceEnabled);
    }

    [Fact]
    public async Task PostPlanApplyAsync_EmptyProfile_RebuildsEmptyProfile_AndReturnsPatchCarryingRoundTrippedState()
    {
        FakeEdhrecCommanderThemeService themeService = new()
        {
            ThemesResult = new EdhrecThemeResult([], false),
        };
        TrackingPatchBuilder patchBuilder = new();
        FakeAnalysisContextBuilder analysisContextBuilder = new(_ => CreateAnalysisContext());
        CutLabApiController controller = CreateController(
            analysisContextBuilder,
            new FakeSimulationService(),
            patchBuilder,
            themeService: themeService);

        CutLabState baseState = CreateState();
        CutLabState state = baseState with
        {
            Intent = baseState.Intent with { PlanProfile = new CutLabPlanProfile() },
        };

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(
            new CutLabPlanApplyApiRequest { CutLabStateJson = CutLabStateSerializer.Serialize(state) },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabPlanApplyApiResponse body = Assert.IsType<CutLabPlanApplyApiResponse>(ok.Value);

        Assert.NotNull(patchBuilder.LastState);
        CutLabPlanProfile rebuilt = patchBuilder.LastState!.Intent.PlanProfile!;
        Assert.Empty(rebuilt.GenericStrategies);
        Assert.Empty(rebuilt.CommanderThemes);
        Assert.False(rebuilt.CommanderThemesUnavailable);
        Assert.Empty(body.AppliedStrategies);
        Assert.Empty(body.AppliedThemes);
        Assert.False(body.CommanderThemesUnavailable);
        Assert.Equal(0, analysisContextBuilder.BuildCalls);
        CutLabResolvedFloorDto resolvedFloor = Assert.Single(body.Patch.ResolvedFloors!);
        Assert.Equal("patch-only", resolvedFloor.RoleKey);

        CutLabState roundTripped = CutLabStateSerializer.Deserialize(body.Patch.CutLabStateJson);
        Assert.NotNull(roundTripped.Intent.PlanProfile);
        Assert.Empty(roundTripped.Intent.PlanProfile!.GenericStrategies);
        Assert.Empty(roundTripped.Intent.PlanProfile.CommanderThemes);
    }

    [Fact]
    public async Task PostPlanApplyAsync_NonEmptyProfile_FiltersUnknownSlugs_ResolvesKnownThemeFromEdhrec_AndReturnsPatchState()
    {
        CutLabCommanderTheme knownTheme = new() { Slug = "theme-a", DisplayName = "Theme A", DeckCount = 42 };
        FakeEdhrecCommanderThemeService themeService = new()
        {
            ThemesResult = new EdhrecThemeResult([knownTheme], false),
        };
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(
            new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()),
            new FakeSimulationService(),
            patchBuilder,
            themeService: themeService);

        CutLabState baseState = CreateState();
        CutLabState state = baseState with
        {
            Intent = baseState.Intent with
            {
                PlanProfile = new CutLabPlanProfile
                {
                    GenericStrategies = ["combo", "not-a-real-strategy"],
                    CommanderThemes =
                    [
                        new CutLabCommanderTheme { Slug = "theme-a" },
                        new CutLabCommanderTheme { Slug = "unknown-theme" },
                    ],
                },
            },
        };

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(
            new CutLabPlanApplyApiRequest { CutLabStateJson = CutLabStateSerializer.Serialize(state) },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabPlanApplyApiResponse body = Assert.IsType<CutLabPlanApplyApiResponse>(ok.Value);

        Assert.NotNull(patchBuilder.LastState);
        CutLabPlanProfile rebuilt = patchBuilder.LastState!.Intent.PlanProfile!;
        Assert.Equal(["combo"], rebuilt.GenericStrategies);
        CutLabCommanderTheme rebuiltTheme = Assert.Single(rebuilt.CommanderThemes);
        Assert.Equal("theme-a", rebuiltTheme.Slug);
        Assert.Equal("Theme A", rebuiltTheme.DisplayName);
        Assert.Equal(42, rebuiltTheme.DeckCount);
        Assert.False(rebuilt.CommanderThemesUnavailable);
        Assert.Equal(["Commander"], themeService.CommanderThemeCalls);
        Assert.Equal(["combo"], body.AppliedStrategies);
        Assert.Equal(["theme-a"], body.AppliedThemes);
        Assert.False(body.CommanderThemesUnavailable);

        CutLabState roundTripped = CutLabStateSerializer.Deserialize(body.Patch.CutLabStateJson);
        Assert.Equal(["combo"], roundTripped.Intent.PlanProfile!.GenericStrategies);
        Assert.Equal("theme-a", Assert.Single(roundTripped.Intent.PlanProfile.CommanderThemes).Slug);
    }

    [Fact]
    public async Task PostPlanApplyAsync_Archetype_SurvivesBuildPlanProfileRebuild()
    {
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService(), patchBuilder);
        CutLabState baseState = CreateState();
        CutLabState state = baseState with { Intent = baseState.Intent with { PlanProfile = new CutLabPlanProfile { Archetype = "stax" } } };

        await controller.PostPlanApplyAsync(new CutLabPlanApplyApiRequest { CutLabStateJson = CutLabStateSerializer.Serialize(state) }, CancellationToken.None);

        Assert.Equal("stax", patchBuilder.LastState!.Intent.PlanProfile!.Archetype);
    }

    [Fact]
    public async Task PostPlanApplyAsync_Archetype_Changed_ReplacesDefaultGoals_ReportsReplaced()
    {
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService(), patchBuilder);
        CutLabState state = CreateState();

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(new CutLabPlanApplyApiRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(state with { Intent = state.Intent with { PlanProfile = new CutLabPlanProfile { Archetype = "stax" } } }),
        }, CancellationToken.None);

        CutLabPlanApplyApiResponse body = Assert.IsType<CutLabPlanApplyApiResponse>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.Equal("stax", body.AppliedArchetype);
        Assert.Equal(CutLabArchetypeGoalOutcome.Replaced, body.GoalOutcome);
        Assert.Equal(patchBuilder.LastState!.Goals, body.AppliedGoals);
        Assert.False(CutLabStateSerializer.Deserialize(body.Patch.CutLabStateJson).GoalsCustomized);
    }

    [Fact]
    public async Task PostPlanApplyAsync_Archetype_Changed_CustomGoalsKept_ReportsKept()
    {
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService(), patchBuilder);
        CutLabState state = CreateState() with { Goals = new CutLabGoalSettings { CommanderByTurn = 9 } };

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(new CutLabPlanApplyApiRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(state with { Intent = state.Intent with { PlanProfile = new CutLabPlanProfile { Archetype = "stax" } } }),
        }, CancellationToken.None);

        CutLabPlanApplyApiResponse body = Assert.IsType<CutLabPlanApplyApiResponse>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.Equal(CutLabArchetypeGoalOutcome.Kept, body.GoalOutcome);
        Assert.Equal(9, body.AppliedGoals.CommanderByTurn);
        CutLabArchetypeEntry archetype = Assert.IsType<CutLabArchetypeEntry>(CutLabArchetypeCatalog.Entries.Single(entry => entry.Slug == "stax"));
        Assert.Equal(archetype.DefaultGoals, body.ArchetypeDefaultGoals);
    }

    [Fact]
    public async Task PostPlanApplyAsync_Archetype_ChainReturnsToStart_RestoresChainStartGoals()
    {
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService(), patchBuilder);
        CutLabGoalSettings initialGoals = new() { CommanderByTurn = 4, EngineByTurn = 5, RepresentativeLineByTurn = 6 };
        CutLabState state = CreateState() with
        {
            Goals = CutLabArchetypeCatalog.Entries.Single(entry => entry.Slug == "stax").DefaultGoals,
            Intent = CreateState().Intent with { PlanProfile = new CutLabPlanProfile { Archetype = null } },
        };

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(new CutLabPlanApplyApiRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(state),
            PriorArchetype = "stax",
            ChainStartArchetype = null,
            ChainStartGoals = initialGoals,
        }, CancellationToken.None);

        CutLabPlanApplyApiResponse body = Assert.IsType<CutLabPlanApplyApiResponse>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.Equal(CutLabArchetypeGoalOutcome.Unchanged, body.GoalOutcome);
        Assert.Equal(initialGoals, body.AppliedGoals);
        Assert.Equal(initialGoals, patchBuilder.LastState!.Goals);
    }

    [Theory]
    [InlineData("stax", true, CutLabArchetypeGoalOutcome.Unchanged, 5)]
    [InlineData("control", true, CutLabArchetypeGoalOutcome.Kept, 5)]
    [InlineData("control", null, CutLabArchetypeGoalOutcome.Replaced, 7)]
    public async Task PostPlanApplyAsync_ArchetypeChain_UsesChainStartGoalProvenance(
        string archetype, bool? chainStartCustomized, CutLabArchetypeGoalOutcome expectedOutcome, int expectedTurn)
    {
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService(), patchBuilder);
        CutLabState baseState = CreateState();
        CutLabState state = baseState with
        {
            Goals = new CutLabGoalSettings { CommanderByTurn = 4, EngineByTurn = 3, RepresentativeLineByTurn = 7 },
            GoalsCustomized = false,
            Intent = baseState.Intent with { PlanProfile = new CutLabPlanProfile { Archetype = archetype } },
        };
        var payload = new CutLabPlanApplyApiRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(state),
            PriorArchetype = "control",
            ChainStartArchetype = "stax",
            ChainStartGoals = new CutLabGoalSettings { CommanderByTurn = 2, EngineByTurn = 3, RepresentativeLineByTurn = 5 },
            ChainStartGoalsCustomized = chainStartCustomized,
        };

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(payload, CancellationToken.None);

        CutLabPlanApplyApiResponse body = Assert.IsType<CutLabPlanApplyApiResponse>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.Equal(expectedOutcome, body.GoalOutcome);
        Assert.Equal(expectedTurn, body.AppliedGoals.RepresentativeLineByTurn);
        Assert.Equal(chainStartCustomized ?? false, CutLabStateSerializer.Deserialize(body.Patch.CutLabStateJson).GoalsCustomized);
    }

    [Fact]
    public async Task PostPlanApplyAsync_Archetype_Unchanged_GoalsUntouched_ReportsUnchanged()
    {
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService(), patchBuilder);
        CutLabState baseState = CreateState();
        CutLabState state = baseState with { Goals = new CutLabGoalSettings { CommanderByTurn = 9 }, Intent = baseState.Intent with { PlanProfile = new CutLabPlanProfile { Archetype = "stax" } } };

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(new CutLabPlanApplyApiRequest { CutLabStateJson = CutLabStateSerializer.Serialize(state), PriorArchetype = "stax" }, CancellationToken.None);

        CutLabPlanApplyApiResponse body = Assert.IsType<CutLabPlanApplyApiResponse>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.Equal(CutLabArchetypeGoalOutcome.Unchanged, body.GoalOutcome);
        Assert.Equal(9, body.AppliedGoals.CommanderByTurn);
    }

    [Fact]
    public async Task PostPlanApplyAsync_Archetype_ChainStartGoalsOutOfRange_ClampsPersistedGoals()
    {
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService(), patchBuilder);
        CutLabState state = CreateState() with
        {
            Goals = CutLabArchetypeCatalog.Entries.Single(entry => entry.Slug == "stax").DefaultGoals,
            Intent = CreateState().Intent with { PlanProfile = new CutLabPlanProfile { Archetype = null } },
        };

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(new CutLabPlanApplyApiRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(state),
            PriorArchetype = "stax",
            ChainStartArchetype = null,
            ChainStartGoals = new CutLabGoalSettings { CommanderByTurn = 99, EngineByTurn = -1, RepresentativeLineByTurn = 0 },
        }, CancellationToken.None);

        CutLabPlanApplyApiResponse body = Assert.IsType<CutLabPlanApplyApiResponse>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.Equal(15, body.AppliedGoals.CommanderByTurn);
        Assert.Equal(1, body.AppliedGoals.EngineByTurn);
        Assert.Equal(1, body.AppliedGoals.RepresentativeLineByTurn);
        Assert.Equal(body.AppliedGoals, patchBuilder.LastState!.Goals);
    }

    [Fact]
    public async Task PostPlanApplyAsync_Archetype_InvalidSlug_AppliedArchetypeNull()
    {
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService(), patchBuilder);
        CutLabState baseState = CreateState();

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(new CutLabPlanApplyApiRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(baseState with { Intent = baseState.Intent with { PlanProfile = new CutLabPlanProfile { Archetype = "invalid" } } }),
        }, CancellationToken.None);

        CutLabPlanApplyApiResponse body = Assert.IsType<CutLabPlanApplyApiResponse>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.Null(body.AppliedArchetype);
        Assert.Null(body.ArchetypeDefaultGoals);
    }

    [Fact]
    public async Task PostPlanApplyAsync_Archetype_Cleared_ArchetypeDefaultGoalsNull()
    {
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService(), patchBuilder);
        CutLabState baseState = CreateState();

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(new CutLabPlanApplyApiRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(baseState with { Intent = baseState.Intent with { PlanProfile = new CutLabPlanProfile { Archetype = null } } }),
            PriorArchetype = "stax",
        }, CancellationToken.None);

        CutLabPlanApplyApiResponse body = Assert.IsType<CutLabPlanApplyApiResponse>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.Null(body.AppliedArchetype);
        Assert.Null(body.ArchetypeDefaultGoals);
    }

    [Fact]
    public async Task PostPlanApplyAsync_ThemeServiceUnavailable_PreservesSlugsAndStripsThemeMetadata()
    {
        FakeEdhrecCommanderThemeService themeService = new()
        {
            ThemesResult = new EdhrecThemeResult([], true),
        };
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(
            new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()),
            new FakeSimulationService(),
            patchBuilder,
            themeService: themeService);

        CutLabState baseState = CreateState();
        CutLabState state = baseState with
        {
            Intent = baseState.Intent with
            {
                PlanProfile = new CutLabPlanProfile
                {
                    GenericStrategies = ["combo"],
                    CommanderThemes =
                    [
                        new CutLabCommanderTheme { Slug = "voltron", DisplayName = "Injected Voltron", DeckCount = 99 },
                        new CutLabCommanderTheme { Slug = "stax", DisplayName = "Injected Stax", DeckCount = 88 },
                    ],
                },
            },
        };

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(
            new CutLabPlanApplyApiRequest { CutLabStateJson = CutLabStateSerializer.Serialize(state) },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        Assert.IsType<CutLabPlanApplyApiResponse>(ok.Value);
        CutLabPlanProfile rebuilt = patchBuilder.LastState!.Intent.PlanProfile!;
        Assert.Equal(["combo"], rebuilt.GenericStrategies);
        CutLabCommanderTheme[] rebuiltThemes = rebuilt.CommanderThemes.ToArray();
        Assert.Equal(["voltron", "stax"], rebuiltThemes.Select(theme => theme.Slug));
        Assert.All(rebuiltThemes, theme =>
        {
            Assert.Equal(string.Empty, theme.DisplayName);
            Assert.Equal(0, theme.DeckCount);
        });
        Assert.True(rebuilt.CommanderThemesUnavailable);
        CutLabPlanApplyApiResponse body = Assert.IsType<CutLabPlanApplyApiResponse>(ok.Value);
        Assert.Equal(["combo"], body.AppliedStrategies);
        Assert.Equal(["voltron", "stax"], body.AppliedThemes);
        Assert.True(body.CommanderThemesUnavailable);
        CutLabState roundTripped = CutLabStateSerializer.Deserialize(((CutLabPlanApplyApiResponse)ok.Value).Patch.CutLabStateJson)!;
        Assert.Equal(["voltron", "stax"], roundTripped.Intent.PlanProfile!.CommanderThemes.Select(theme => theme.Slug));
    }

    [Fact]
    public async Task PostPlanApplyAsync_ThemeServiceUnavailable_EmptyPostedThemes_PreservesPriorSelection()
    {
        FakeEdhrecCommanderThemeService themeService = new()
        {
            ThemesResult = new EdhrecThemeResult([], true),
        };
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(
            new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()),
            new FakeSimulationService(),
            patchBuilder,
            themeService: themeService);
        CutLabState state = CreateStateWithUnavailableThemeProfile();

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(
            new CutLabPlanApplyApiRequest { CutLabStateJson = CutLabStateSerializer.Serialize(state) },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabPlanApplyApiResponse body = Assert.IsType<CutLabPlanApplyApiResponse>(ok.Value);
        CutLabState roundTripped = CutLabStateSerializer.Deserialize(body.Patch.CutLabStateJson);
        CutLabPlanProfile profile = roundTripped.Intent.PlanProfile!;
        Assert.Equal(["voltron", "stax"], profile.CommanderThemes.Select(theme => theme.Slug));
        Assert.True(profile.CommanderThemesUnavailable);
    }

    [Fact]
    public async Task PostDecideAsync_PriorOutageFlagSet_PreservesFlagAndCheckedThemesThroughDecision()
    {
        CutLabState state = CreateStateWithUnavailableThemeProfile();
        CutLabApiController controller = CreateController(
            new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)),
            new FakeSimulationService());

        ActionResult<CutLabDecideApiResponse> response = await controller.PostDecideAsync(
            new CutLabDecideApiRequest
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
                CardName = "Arcane Signet",
                Decision = CutLabDecideAction.Accept,
            },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabDecideApiResponse body = Assert.IsType<CutLabDecideApiResponse>(ok.Value);
        CutLabState roundTripped = CutLabStateSerializer.Deserialize(body.Patch.CutLabStateJson);
        CutLabPlanProfile profile = roundTripped.Intent.PlanProfile!;
        Assert.Equal(["voltron", "stax"], profile.CommanderThemes.Select(theme => theme.Slug));
        Assert.True(profile.CommanderThemesUnavailable);
    }

    [Fact]
    public async Task PostPlanApplyAsync_ThemeServiceRecovered_EmptyPostedThemesAfterOutageRender_PreservesPriorSelection()
    {
        FakeEdhrecCommanderThemeService themeService = new()
        {
            ThemesResult = new EdhrecThemeResult(
            [
                new CutLabCommanderTheme { Slug = "voltron", DisplayName = "Voltron", DeckCount = 42 },
                new CutLabCommanderTheme { Slug = "stax", DisplayName = "Stax", DeckCount = 24 },
            ], false),
        };
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(
            new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()),
            new FakeSimulationService(),
            patchBuilder,
            themeService: themeService);
        CutLabState state = CreateStateWithUnavailableThemeProfile();

        ActionResult<CutLabPlanApplyApiResponse> response = await controller.PostPlanApplyAsync(
            new CutLabPlanApplyApiRequest { CutLabStateJson = CutLabStateSerializer.Serialize(state) },
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(response.Result);
        CutLabPlanApplyApiResponse body = Assert.IsType<CutLabPlanApplyApiResponse>(ok.Value);
        CutLabState roundTripped = CutLabStateSerializer.Deserialize(body.Patch.CutLabStateJson);
        CutLabCommanderTheme[] themes = roundTripped.Intent.PlanProfile!.CommanderThemes.ToArray();
        Assert.Equal(["voltron", "stax"], themes.Select(theme => theme.Slug));
        Assert.Equal(["Voltron", "Stax"], themes.Select(theme => theme.DisplayName));
        Assert.Equal([42, 24], themes.Select(theme => theme.DeckCount));
        Assert.False(roundTripped.Intent.PlanProfile.CommanderThemesUnavailable);
    }

    [Fact]
    public void BuildPlanProfile_ThemesRecoverAfterPriorOutageWithNoPostedThemes_PreservesSlugsAndRestoresMetadata()
    {
        CutLabCommanderTheme voltron = new() { Slug = "voltron", DisplayName = "Voltron", DeckCount = 42 };
        CutLabCommanderTheme stax = new() { Slug = "stax", DisplayName = "Stax", DeckCount = 24 };
        CutLabPlanProfile priorProfile = new()
        {
            CommanderThemes =
            [
                new CutLabCommanderTheme { Slug = "voltron" },
                new CutLabCommanderTheme { Slug = "stax" },
            ],
            CommanderThemesUnavailable = true,
        };

        CutLabPlanProfile rebuilt = CutLabPageService.BuildPlanProfile(
            [],
            [],
            null,
            priorProfile,
            new EdhrecThemeResult([voltron, stax], false));

        Assert.Equal(["voltron", "stax"], rebuilt.CommanderThemes.Select(theme => theme.Slug));
        Assert.Equal(["Voltron", "Stax"], rebuilt.CommanderThemes.Select(theme => theme.DisplayName));
        Assert.Equal([42, 24], rebuilt.CommanderThemes.Select(theme => theme.DeckCount));
        Assert.False(rebuilt.CommanderThemesUnavailable);
    }

    [Fact]
    public async Task PostRoleOverrideAsync_CrossSiteOrigin_ReturnsForbidden()
    {
        var controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService(), sameOrigin: false);
        var result = await controller.PostRoleOverrideAsync(RoleRequest(), default);
        Assert.Equal(403, Assert.IsType<ObjectResult>(result.Result).StatusCode);
    }

    [Fact]
    public async Task PostRoleOverrideAsync_BlankCardName_ReturnsBadRequest()
    {
        var controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService());
        var result = await controller.PostRoleOverrideAsync(RoleRequest() with { CardName = " " }, default);
        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task PostRoleOverrideAsync_CommanderCard_ReturnsBadRequestWithoutSimulatingOrPatching()
    {
        var simulation = new FakeSimulationService();
        var patchBuilder = new TrackingPatchBuilder();
        var controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), simulation, patchBuilder);
        var result = await controller.PostRoleOverrideAsync(RoleRequest() with { CardName = "Commander" }, default);
        var body = Assert.IsType<BadRequestObjectResult>(result.Result).Value!;
        Assert.Equal(CutLabMessages.RoleOverrideCommanderMessage, body.GetType().GetProperty("Message")!.GetValue(body));
        Assert.Null(body.GetType().GetProperty("FormFallback"));
        Assert.Equal(0, simulation.Calls);
        Assert.Null(patchBuilder.LastState);
    }

    [Fact]
    public async Task PostRoleOverrideAsync_NoOpEdit_ReturnsUnchangedWithoutPatch()
    {
        var simulation = new FakeSimulationService();
        var patchBuilder = new TrackingPatchBuilder();
        var controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), simulation, patchBuilder);
        var result = await controller.PostRoleOverrideAsync(RoleRequest() with { Operation = CutLabRoleOverrideOperation.Reset }, default);
        var body = Assert.IsType<CutLabRoleOverrideApiResponse>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.True(body.Unchanged);
        Assert.Null(body.Patch);
        Assert.False(body.RoleEdited);
        Assert.Equal("Arcane Signet", body.CardName);
        Assert.Equal(0, simulation.Calls);
        Assert.Null(patchBuilder.LastState);
    }

    [Fact]
    public async Task PostRoleOverrideAsync_ProvenEquivalenceEnabled_ForwardsFlagToPatchBuilder()
    {
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(
            new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)),
            new FakeSimulationService(),
            patchBuilder,
            featureFlags: EnabledProvenEquivalenceFlag());

        ActionResult<CutLabRoleOverrideApiResponse> response = await controller.PostRoleOverrideAsync(
            RoleRequest(), CancellationToken.None);

        Assert.IsType<OkObjectResult>(response.Result);
        Assert.True(patchBuilder.LastProvenEquivalenceEnabled);
    }

    [Fact]
    public async Task PostRoleOverrideAsync_NonTerminalNextProposal_ReturnsComposedGlanceLine()
    {
        var controller = CreateController(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)), new FakeSimulationService());
        var response = await controller.PostRoleOverrideAsync(RoleRequest(), default);
        var payload = Assert.IsType<CutLabRoleOverrideApiResponse>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.False(payload.Unchanged);
        Assert.True(payload.RoleEdited);
        Assert.Contains("draw", payload.RoleKeys);
        AssertComposedGlance(Assert.IsType<CutLabUiPatchDto>(payload.Patch));
    }

    [Fact]
    public async Task PostPlanApplyAsync_NonTerminalNextProposal_ReturnsComposedGlanceLine()
    {
        var controller = CreateController(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)), new FakeSimulationService());
        var response = await controller.PostPlanApplyAsync(new CutLabPlanApplyApiRequest
        {
            CutLabStateJson = RoleRequest().CutLabStateJson,
        }, default);
        var payload = Assert.IsType<CutLabPlanApplyApiResponse>(Assert.IsType<OkObjectResult>(response.Result).Value);
        AssertComposedGlance(payload.Patch);
    }

    private static void AssertComposedGlance(CutLabUiPatchDto patch)
    {
        var proposal = Assert.IsType<CutLabDecideNextProposalDto>(patch.NextProposal);
        Assert.False(proposal.IsTerminal);
        Assert.False(string.IsNullOrWhiteSpace(proposal.GlanceLine));
        var deltas = Assert.IsType<CutLabDecideProposalDeltasDto>(patch.ProposalDeltas);
        Assert.Equal(CutLabViewModel.ComposeProposalGlance(new CutLabProposalDeltas
        {
            ChangedFamilyCount = deltas.ChangedFamilyCount,
            Deltas = deltas.Deltas.Select(delta => new CutLabMetricDelta
            {
                Label = delta.Label,
                Delta = delta.Delta,
                Unit = delta.Unit,
                IsMeaningful = delta.IsMeaningful,
            }).ToArray(),
        }, CutLabMessages.NoChangeMessage), proposal.GlanceLine);
    }

    [Fact]
    public async Task PostRoleOverrideAsync_AddRole_ReturnsPatchRolesAndEditedFlag()
    {
        await AssertRolePatchAsync(false);
    }

    [Fact]
    public async Task PostRoleOverrideAsync_BaselineRebuildThrows_ReturnsPatchWithNullBaseline()
    {
        await AssertRolePatchAsync(true);
    }

    private static async Task AssertRolePatchAsync(bool throwOnBaseline)
    {
        var simulation = new FakeSimulationService { ThrowOnBaseline = throwOnBaseline };
        var controller = CreateController(new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)), simulation);
        var request = RoleRequest() with
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState(decisions:
            [
                new CutLabDecision
                {
                    CardName = "Counterspell",
                    Kind = CutLabDecisionKind.Deferred,
                    Round = CutLabCutRoundEngine.Round2Key,
                    Ordinal = 1,
                },
            ])),
        };
        var result = await controller.PostRoleOverrideAsync(request, default);
        var body = Assert.IsType<CutLabRoleOverrideApiResponse>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.NotNull(body.Patch);
        Assert.False(body.Unchanged);
        Assert.Contains("draw", body.RoleKeys);
        Assert.Contains("Card draw", body.RoleLabel);
        Assert.True(body.RoleEdited);
        var state = CutLabStateSerializer.Deserialize(body.Patch.CutLabStateJson)!;
        Assert.Contains("draw", Assert.Single(state.RoleOverrides).Added);
        Assert.Equal(throwOnBaseline, state.BaselineSnapshot is null);
        Assert.Equal(CutLabStateSerializer.Deserialize(request.CutLabStateJson)!.Decisions, state.Decisions);
    }

    [Fact]
    public async Task RoleEdit_FlagFlippedBetweenEditAndPatch_SameModeThroughout()
    {
        string flag = CutLabSimPlanRoleMapper.SimFinalRolesFlagKey;
        var flags = new FakeFeatureFlagCache(new Dictionary<string, bool>
        {
            [flag] = true,
            [CutLabStructuralFindings.FunctionalTwinsFlagKey] = false,
        });
        var simulation = new FakeSimulationService { AfterBaseline = () => flags.Flags[flag] = false };
        var builder = new FakeAnalysisContextBuilder(_ => CreateAnalysisContext());
        var floors = new PassThroughFloorResolver();
        using var services = new ServiceCollection()
            .AddSingleton<IFeatureFlagCache>(flags)
            .AddScoped<ICutLabSimMode, CutLabSimMode>()
            .AddSingleton<ICutLabSimulationService>(simulation)
            .AddSingleton<ICutLabSimRolesProvider, CutLabRoleEditServiceTests.CapturingRolesProvider>()
            .AddSingleton<ICutLabAnalysisContextBuilder>(builder)
            .AddSingleton<ICutLabFloorResolver>(floors)
            .AddSingleton<ILogger<CutLabRoleEditService>>(NullLogger<CutLabRoleEditService>.Instance)
            .AddScoped<ICutLabRoleEditService, CutLabRoleEditService>()
            .AddScoped<ICutLabUiPatchBuilder, CutLabUiPatchBuilder>()
            .BuildServiceProvider();
        using var scope = services.CreateScope();
        var controller = CreateController(builder, simulation,
            scope.ServiceProvider.GetRequiredService<ICutLabUiPatchBuilder>(),
            floorResolver: floors, featureFlags: flags,
            roleEditService: scope.ServiceProvider.GetRequiredService<ICutLabRoleEditService>());

        var response = await controller.PostRoleOverrideAsync(RoleRequest(), default);

        var payload = Assert.IsType<CutLabRoleOverrideApiResponse>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.NotNull(payload.Patch);
        Assert.False(flags.Flags[flag]);
        Assert.Equal(2 + simulation.DeltaCalls, simulation.RoleCarriers.Count);
        Assert.All(simulation.RoleCarriers, roles => Assert.NotNull(roles));
    }

    [Fact]
    public async Task PostRoleOverrideAsync_PatchBuildThrows_ReturnsFormFallbackBadRequest()
    {
        ThrowingPatchBuilder patchBuilder = new();
        var controller = CreateController(
            new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()),
            new FakeSimulationService(),
            patchBuilder,
            featureFlags: EnabledProvenEquivalenceFlag());
        var result = await controller.PostRoleOverrideAsync(RoleRequest(), default);
        var body = Assert.IsType<BadRequestObjectResult>(result.Result).Value!;
        Assert.True(patchBuilder.LastProvenEquivalenceEnabled);
        Assert.Equal(CutLabMessages.NoChangeMessage, body.GetType().GetProperty("Message")!.GetValue(body));
        Assert.Equal(true, body.GetType().GetProperty("FormFallback")!.GetValue(body));
    }

    [Fact]
    public void Constructor_NullRoleEditService_ThrowsArgumentNullException()
    {
        var error = Assert.Throws<ArgumentNullException>(() => new CutLabApiController(
            new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new PassThroughFloorResolver(),
            new TrackingPatchBuilder(), new FakeCutLabWhatifService(),
            new FakeFeatureFlagCache(new Dictionary<string, bool>()), NullLogger<CutLabApiController>.Instance, null!));
        Assert.Equal("roleEditService", error.ParamName);
    }

    [Fact]
    public void PostRoleOverrideAsync_RequiresFeatureGateAndSizeLimit()
    {
        var method = typeof(CutLabApiController).GetMethod(nameof(CutLabApiController.PostRoleOverrideAsync))!;
        Assert.Equal("tool.cut-lab.enabled", method.GetCustomAttribute<FeatureFlagGateAttribute>()!.Key);
        Assert.Equal(2L * 1024 * 1024, method.CustomAttributes.Single(attribute => attribute.AttributeType == typeof(RequestSizeLimitAttribute)).ConstructorArguments[0].Value);
        Assert.Equal("role-override", method.GetCustomAttribute<HttpPostAttribute>()!.Template);
    }

    [Fact]
    public async Task PostRefreshAsync_ProvenEquivalenceEnabled_ForwardsFlagToPatchBuilder()
    {
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(
            new FakeAnalysisContextBuilder(workingList => CreateAnalysisContext(workingList)),
            new FakeSimulationService(),
            patchBuilder,
            featureFlags: EnabledProvenEquivalenceFlag());

        ActionResult<CutLabDecideApiResponse> response = await controller.PostRefreshAsync(
            new CutLabRefreshApiRequest { CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()) },
            CancellationToken.None);

        Assert.IsType<OkObjectResult>(response.Result);
        Assert.True(patchBuilder.LastProvenEquivalenceEnabled);
    }

    [Fact]
    public async Task PostRefreshAsync_PreservesDecisions()
    {
        CutLabState state = CreateState(decisions:
        [
            new CutLabDecision { CardName = "Arcane Signet", Kind = CutLabDecisionKind.Rejected, Round = CutLabCutRoundEngine.Round1Key, Ordinal = 1 },
        ]);
        TrackingPatchBuilder patchBuilder = new();
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService(), patchBuilder);

        ActionResult<CutLabDecideApiResponse> response = await controller.PostRefreshAsync(
            new CutLabRefreshApiRequest { CutLabStateJson = CutLabStateSerializer.Serialize(state) }, default);

        Assert.IsType<OkObjectResult>(response.Result);
        Assert.Equal(state.Decisions, patchBuilder.LastState!.Decisions);
    }

    [Fact]
    public async Task PostRefreshAsync_ReturnsBadRequest_WhenPostedStateIsGarbage()
    {
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService());

        ActionResult<CutLabDecideApiResponse> response = await controller.PostRefreshAsync(
            new CutLabRefreshApiRequest { CutLabStateJson = "not-json" }, default);

        Assert.IsType<BadRequestObjectResult>(response.Result);
    }

    [Fact]
    public async Task PostRefreshAsync_ReturnsForbidden_WhenOriginIsCrossSite()
    {
        CutLabApiController controller = CreateController(new FakeAnalysisContextBuilder(_ => CreateAnalysisContext()), new FakeSimulationService(), sameOrigin: false);

        ActionResult<CutLabDecideApiResponse> response = await controller.PostRefreshAsync(
            new CutLabRefreshApiRequest { CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()) }, default);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(response.Result).StatusCode);
    }

    [Fact]
    public void PostRefreshAsync_RequiresFeatureGateAndSizeLimit()
    {
        var method = typeof(CutLabApiController).GetMethod(nameof(CutLabApiController.PostRefreshAsync))!;
        Assert.Equal("tool.cut-lab.enabled", method.GetCustomAttribute<FeatureFlagGateAttribute>()!.Key);
        Assert.Equal(2L * 1024 * 1024, method.CustomAttributes.Single(attribute => attribute.AttributeType == typeof(RequestSizeLimitAttribute)).ConstructorArguments[0].Value);
        Assert.Equal("refresh", method.GetCustomAttribute<HttpPostAttribute>()!.Template);
    }

    private static CutLabRoleOverrideApiRequest RoleRequest() => new()
    {
        CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
        CardName = "Arcane Signet",
        Role = "draw",
        Operation = CutLabRoleOverrideOperation.Add,
    };

    private static FakeFeatureFlagCache EnabledProvenEquivalenceFlag()
        => new(new Dictionary<string, bool>
        {
            [CutLabStructuralFindings.ProvenEquivalenceFlagKey] = true,
        });

    private static CutLabApiController CreateController(
        FakeAnalysisContextBuilder builder,
        ICutLabSimulationService simulation,
        ICutLabUiPatchBuilder? patchBuilder = null,
        bool sameOrigin = true,
        ICutLabWhatifService? whatifService = null,
        ICutLabFloorResolver? floorResolver = null,
        IFeatureFlagCache? featureFlags = null,
        ICutLabPlanAffinityFactory? planAffinityFactory = null,
        IEdhrecCommanderThemeService? themeService = null,
        ICutLabRoleEditService? roleEditService = null)
    {
        ICutLabFloorResolver resolvedFloorResolver = floorResolver ?? new PassThroughFloorResolver();
        IFeatureFlagCache resolvedFeatureFlags = featureFlags ?? new FakeFeatureFlagCache(new Dictionary<string, bool>
        {
            [CutLabStructuralFindings.FunctionalTwinsFlagKey] = false,
        });
        CutLabApiController controller = new(
            builder,
            resolvedFloorResolver,
            patchBuilder ?? new CutLabUiPatchBuilder(builder, simulation, resolvedFloorResolver),
            whatifService ?? new FakeCutLabWhatifService(),
            resolvedFeatureFlags,
            NullLogger<CutLabApiController>.Instance,
            roleEditService ?? new CutLabRoleEditService(simulation, NullLogger<CutLabRoleEditService>.Instance),
            planAffinityFactory: planAffinityFactory,
            themeService: themeService)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext(),
            },
        };
        controller.Request.Scheme = "https";
        controller.Request.Host = new HostString("deckflow.test");
        controller.Request.Headers.Origin = sameOrigin ? "https://deckflow.test" : "https://evil.test";
        return controller;
    }

    private static CutLabState CreateState(
        IReadOnlyList<CutLabPoolCard>? pool = null,
        IReadOnlyList<CutLabDecision>? decisions = null,
        IReadOnlyList<CutLabRoleFloor>? roleFloors = null)
        => new()
        {
            Commander = "Commander",
            Pool = pool ?? [Card("Commander", quantity: 1, isCommander: true, isLocked: true), Card("Arcane Signet", quantity: 1), Card("Counterspell", quantity: 1), Card("Basic Filler", quantity: 99, isLocked: true)],
            Decisions = decisions ?? [],
            RoleFloors = roleFloors ?? [],
            Intent = new CutLabIntent
            {
                PlayExperience = "Focused",
                Bracket = 3,
            },
        };

    private static CutLabState CreateStateWithUnavailableThemeProfile()
    {
        CutLabState baseState = CreateState();
        return baseState with
        {
            Intent = baseState.Intent with
            {
                PlanProfile = new CutLabPlanProfile
                {
                    GenericStrategies = ["combo"],
                    CommanderThemes =
                    [
                        new CutLabCommanderTheme { Slug = "voltron" },
                        new CutLabCommanderTheme { Slug = "stax" },
                    ],
                    CommanderThemesUnavailable = true,
                },
            },
        };
    }

    private static CutLabPoolCard Card(string name, int quantity = 1, bool isCommander = false, bool isLocked = false)
        => new()
        {
            Name = name,
            Quantity = quantity,
            TypeLine = isCommander ? "Legendary Creature" : "Spell",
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
                "Round 1 Card" => ["engines"],
                "Round 2 Card" => ["draw"],
                "Deferred Card" => ["payoffs"],
                _ => [],
            };

            rolesByCardName[card.Name] = roles;
            foreach (string role in roles)
            {
                roleCounts[role] = roleCounts.TryGetValue(role, out int count) ? count + card.Quantity : card.Quantity;
            }
            double manaValue = card.Name switch
            {
                "Counterspell" => 2,
                "Round 1 Card" => 1,
                "Helper Card" => 4,
                "Round 2 Card" => 3,
                "Support Card" => 4,
                "Deferred Card" => 5,
                _ => 1,
            };

            // Why: "Round 2 Card" must earn its round-2 slot from a DISCRIMINATING finding.
            // It previously earned it from an EnablerStarved finding, which is a combo advisory
            // and no longer counts toward the tally, so the card would silently drop to round 3
            // and this fixture would stop covering the round-2 hop. A shared category on exactly
            // two cards trips ComputeStrandedSubthemes (StrandedThemeMinCards 2, Max 4).
            // "Support Card" is locked, so it cannot enter the proposal queue itself.
            IReadOnlyList<string> categories = card.Name switch
            {
                "Round 2 Card" or "Support Card" => ["stranded-theme"],
                _ => [],
            };
            analyzedCards.Add(new CutLabAnalyzedCard(card.Name, manaValue, false, roles, categories)
            {
                Quantity = card.Quantity,
            });
        }

        IReadOnlyList<SpellbookAlmostCombo> almostCombos = [];
        if (cards.Any(card => card.Name == "Round 1 Card") || cards.Any(card => card.Name == "Round 2 Card"))
        {
            almostCombos =
            [
                new SpellbookAlmostCombo("Missing Piece A", ["Round 1 Card", "Helper Card"], ["Win"], "Assemble both."),
                new SpellbookAlmostCombo("Missing Piece B", ["Round 2 Card", "Support Card"], ["Value"], "Assemble both."),
            ];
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
                new HashSet<string>(StringComparer.OrdinalIgnoreCase)),
            cards
                .Select(card => new ScryfallCardData
                {
                    Name = card.Name,
                    TypeLine = card.TypeLine,
                    Cmc = card.Name switch
                    {
                        "Counterspell" => 2,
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
        private readonly Dictionary<string, IReadOnlyList<ScryfallCardData>> _cache = new(StringComparer.Ordinal);

        public int BuildCalls { get; private set; }

        public int LastWorkingListCount { get; private set; }

        public IReadOnlyList<string> LastWorkingListNames { get; private set; } = [];

        public IReadOnlyList<ScryfallCardData>? LastPreResolvedCards { get; private set; }

        public Task<CutLabAnalysisContext> BuildAsync(
            IReadOnlyList<CutLabPoolCard> workingList,
            string playExperience,
            IReadOnlyList<string> commanderNames,
            IReadOnlyList<ScryfallCardData>? preResolvedCards = null,
            string? poolKey = null,
            CancellationToken cancellationToken = default)
        {
            BuildCalls++;
            LastWorkingListCount = workingList.Sum(card => card.Quantity);
            LastWorkingListNames = workingList.Select(card => card.Name).ToArray();
            LastPreResolvedCards = preResolvedCards;
            CutLabAnalysisContext context = factory(workingList);
            _cache[CutLabResolvedCardCache.ComputePoolKey(workingList.Select(card => (card.Name, card.Quantity)).ToArray())] = context.ResolvedCards;
            return Task.FromResult(context);
        }

        public bool TryGetCachedResolvedCards(IReadOnlyList<CutLabPoolCard> workingList, out IReadOnlyList<ScryfallCardData>? cards)
        {
            return _cache.TryGetValue(
                CutLabResolvedCardCache.ComputePoolKey(workingList.Select(card => (card.Name, card.Quantity)).ToArray()),
                out cards);
        }

        public Task<CutLabPoolResolution> ResolvePoolCardsAsync(
            IReadOnlyList<CutLabPoolCard> workingList,
            IReadOnlyList<ScryfallCardData>? preResolvedCards = null,
            string? poolKey = null,
            bool failOpenOnLookupErrors = true,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new CutLabPoolResolution(
                _cache.TryGetValue(
                    CutLabResolvedCardCache.ComputePoolKey(workingList.Select(card => (card.Name, card.Quantity)).ToArray()),
                    out IReadOnlyList<ScryfallCardData>? cards)
                    ? cards
                    : Array.Empty<ScryfallCardData>(),
                new Dictionary<string, string>()));

        public void PrimeResolvedCardsCache(
            IReadOnlyList<CutLabPoolCard> workingList,
            IReadOnlyList<ScryfallCardData> resolvedCards,
            IReadOnlyCollection<string>? unresolvedCardNames = null)
        {
            _cache[CutLabResolvedCardCache.ComputePoolKey(workingList.Select(card => (card.Name, card.Quantity)).ToArray())] = resolvedCards;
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

        public void SeedCachedResolvedCards(IReadOnlyList<CutLabPoolCard> workingList)
        {
            _cache[CutLabResolvedCardCache.ComputePoolKey(workingList.Select(card => (card.Name, card.Quantity)).ToArray())] =
                factory(workingList).ResolvedCards;
        }
    }

    private sealed class FakeSimulationService : ICutLabSimulationService
    {
        public IReadOnlyList<CutLabRoleOverride>? RoleOverrides { get; private set; }

        public int Calls { get; private set; }

        public bool ThrowOnBaseline { get; init; }

        public Action? AfterBaseline { get; init; }

        public List<CutLabSimRoles?> RoleCarriers { get; } = [];

        public (int Actual, double Target) LandCounts { get; init; }

        public int DeltaCalls { get; private set; }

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
            Calls++;
            RoleOverrides = roleOverrides;
            RoleCarriers.Add(simRoles);
            if (trialsOverride == ICutLabSimulationService.InLoopTrials && poolKey is null)
            {
                AfterBaseline?.Invoke();
            }

            if (ThrowOnBaseline && trialsOverride == ICutLabSimulationService.InLoopTrials && poolKey is null)
            {
                throw new InvalidOperationException("Baseline rebuild failed.");
            }

            return Task.FromResult(new CutLabSimulationResult
            {
                ActualLands = LandCounts.Actual,
                TargetLands = LandCounts.Target,
            });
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
            Calls++;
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
            Calls++;
            RoleOverrides = roleOverrides;
            DeltaCalls++;
            RoleCarriers.Add(simRoles);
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

    private sealed class PerCardPlanAffinityFactory(bool checkedCommanderThemesAvailable = false, bool includeOffPlanPackage = false) : ICutLabPlanAffinityFactory
    {
        private int _buildCalls;

        public IReadOnlyDictionary<string, CutLabPlanAffinity>? LastAffinities { get; private set; }

        public IReadOnlyList<string> LastAnalyzedCardNames { get; private set; } = [];

        public Task<CutLabPlanAffinityFactoryResult> BuildAsync(
            CutLabPlanProfile? planProfile,
            IReadOnlyList<CutLabAnalyzedCard> analyzedCards,
            IReadOnlyList<string> commanderNames,
            CancellationToken cancellationToken = default)
        {
            _buildCalls++;
            if (_buildCalls == 1 && !checkedCommanderThemesAvailable)
            {
                return Task.FromResult(new CutLabPlanAffinityFactoryResult(null, checkedCommanderThemesAvailable));
            }

            CutLabPlanAffinity offPlan = includeOffPlanPackage
                ? new CutLabPlanAffinity([new CutLabPlanAffinityTheme("tokens", "Tokens")], 0)
                : CutLabPlanAffinity.Neutral;
            LastAnalyzedCardNames = analyzedCards.Select(card => card.Name).ToArray();
            return Task.FromResult(new CutLabPlanAffinityFactoryResult(
                LastAffinities = new Dictionary<string, CutLabPlanAffinity>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Arcane Signet"] = new([], 2),
                    ["Package A"] = offPlan,
                    ["Package B"] = offPlan,
                    ["Package C"] = offPlan,
                    ["Package D"] = offPlan,
                },
                checkedCommanderThemesAvailable));
        }
    }

    private sealed class TrackingPatchBuilder : ICutLabUiPatchBuilder
    {
        public Task<CutLabUiPatchDto> BuildAdjustPatchAsync(CutLabState state, IReadOnlyList<string> commanderNames, CancellationToken cancellationToken = default)
        {
            LastState = state;
            return Task.FromResult(CreatePatch(state));
        }

        public CutLabState? LastState { get; private set; }

        public IReadOnlyDictionary<string, CutLabPlanAffinity>? LastPlanAffinities { get; private set; }

        public bool LastProvenEquivalenceEnabled { get; private set; }

        public Task<CutLabUiPatchDto> BuildAsync(
            CutLabState state,
            string playExperience,
            IReadOnlyList<string> commanderNames,
            bool twinsEnabled,
            IReadOnlyList<ScryfallCardData>? preResolvedCards = null,
            string? poolKey = null,
            IReadOnlyList<CutLabDecideFloorWarningDto>? floorWarnings = null,
            IReadOnlyDictionary<string, CutLabPlanAffinity>? planAffinities = null,
            bool checkedCommanderThemesAvailable = false,
            bool provenEquivalenceEnabled = false,
            CancellationToken cancellationToken = default)
        {
            LastState = state;
            LastPlanAffinities = planAffinities;
            LastProvenEquivalenceEnabled = provenEquivalenceEnabled;
            return Task.FromResult(CreatePatch(state));
        }

        private static CutLabUiPatchDto CreatePatch(CutLabState state)
            => new()
            {
                CutLabStateJson = CutLabStateSerializer.Serialize(state),
                ResolvedFloors =
                [
                    new CutLabResolvedFloorDto
                    {
                        RoleKey = "patch-only",
                        CommanderDisplay = "n/a",
                        SourceLabel = "Bracket",
                        SourceDetail = "Patch builder floor",
                    },
                ],
                WhatifCardInOptions = ["Cut Card"],
                NextProposal = new CutLabDecideNextProposalDto
                {
                    CardName = "Counterspell",
                    RoundKey = CutLabCutRoundEngine.Round1Key,
                },
            };
    }

    private sealed class ThrowingPatchBuilder : ICutLabUiPatchBuilder
    {
        public bool LastProvenEquivalenceEnabled { get; private set; }

        public Task<CutLabUiPatchDto> BuildAdjustPatchAsync(CutLabState state, IReadOnlyList<string> commanderNames, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("boom");

        public Task<CutLabUiPatchDto> BuildAsync(
            CutLabState state,
            string playExperience,
            IReadOnlyList<string> commanderNames,
            bool twinsEnabled,
            IReadOnlyList<ScryfallCardData>? preResolvedCards,
            string? poolKey,
            IReadOnlyList<CutLabDecideFloorWarningDto>? floorWarnings,
            IReadOnlyDictionary<string, CutLabPlanAffinity>? planAffinities,
            bool checkedCommanderThemesAvailable = false,
            bool provenEquivalenceEnabled = false,
            CancellationToken cancellationToken = default)
        {
            LastProvenEquivalenceEnabled = provenEquivalenceEnabled;
            throw new InvalidOperationException("boom");
        }
    }

    private sealed class PassThroughFloorResolver : ICutLabFloorResolver
    {
        public IReadOnlyList<CutLabResolvedFloor> Resolve(
            CutLabState state,
            double commanderManaValue,
            IReadOnlyList<string> commanderNames)
            => state.RoleFloors
                .Select(floor => new CutLabResolvedFloor
                {
                    Role = floor.Role,
                    Floor = floor.Floor,
                    DefaultValue = floor.Floor,
                    IsUserSet = floor.IsUserSet,
                })
                .ToArray();
    }
}
