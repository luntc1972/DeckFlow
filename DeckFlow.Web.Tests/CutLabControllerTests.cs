using DeckFlow.Core.CutLab;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Web.Controllers;
using DeckFlow.Web.Infrastructure;
using DeckFlow.Web.Models;
using DeckFlow.Web.Models.Api;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.CutLab;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using RestSharp;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Tests for <see cref="CutLabController"/> covering the empty form and process error branches.</summary>
public sealed class CutLabControllerTests
{
    [Fact]
    public async Task Process_StaleOriginalEntries_RehydratedTextPreservesAllFields()
    {
        var state = CreateState() with
        {
            OriginalEntries =
            [
                new() { Name = "Sol Ring", Quantity = 1, Board = "mainboard", SetCode = "sa", CollectorNumber = "1", Category = "Ramp" },
                new() { Name = "Counterspell", Quantity = 2, Board = "sideboard", SetCode = "sb", CollectorNumber = "2", Category = "Draw" },
            ],
        };
        var service = new FakeCutLabPageService();
        var controller = CreateController(service);
        var request = new CutLabRequest { CutLabStateJson = CutLabStateSerializer.Serialize(state) };
        await controller.Process(request);
        request.DeckText = request.DeckText.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal) + "\r\n\r\n";
        await controller.Process(request);
        var actual = CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson);
        Assert.Equal(state.OriginalEntries.Count, actual.OriginalEntries.Count);
        for (var i = 0; i < state.OriginalEntries.Count; i++)
        {
            var expected = state.OriginalEntries[i];
            var entry = actual.OriginalEntries[i];
            Assert.Equal(expected.Name, entry.Name);
            Assert.Equal(expected.Quantity, entry.Quantity);
            Assert.Equal(expected.Board, entry.Board);
            Assert.Equal(expected.SetCode, entry.SetCode);
            Assert.Equal(expected.CollectorNumber, entry.CollectorNumber);
            Assert.Equal(expected.Category, entry.Category);
        }
    }

    [Theory]
    [InlineData("", 8, 4)]
    [InlineData("cEDH", 9, 3)]
    public async Task Process_StaleOriginalEntries_PostedBracketMigratesLegacyFloorsOnce(
        string playExperience, int targetedFloor, int massFloor)
    {
        var state = CreateState();
        state = state with
        {
            Intent = state.Intent with { Bracket = 2, PlayExperience = playExperience },
            RoleFloors = [new() { Role = "interaction", Floor = 12, IsUserSet = true }],
            OriginalEntries =
            [
                new() { Name = "Sol Ring", Quantity = 1, Board = "mainboard", SetCode = "sa", CollectorNumber = "1", Category = "Ramp" },
                new() { Name = "Counterspell", Quantity = 1, Board = "sideboard", SetCode = "sb", CollectorNumber = "2", Category = "Draw" },
            ],
        };
        var service = new FakeCutLabPageService();
        await CreateController(service).Process(new CutLabRequest
        {
            DeckText = "1 Plains",
            Bracket = 5,
            CutLabStateJson = CutLabStateSerializer.Serialize(state),
        });
        var actual = CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson, 5);
        Assert.Empty(actual.OriginalEntries);
        Assert.Equal(targetedFloor, Assert.Single(actual.RoleFloors, floor => floor.Role == "interaction-targeted").Floor);
        Assert.Equal(massFloor, Assert.Single(actual.RoleFloors, floor => floor.Role == "interaction-mass").Floor);
    }

    [Fact]
    public async Task Process_StaleOriginalEntries_NoOriginalsPassesJsonUnchanged()
    {
        var json = CutLabStateSerializer.Serialize(CreateState() with { OriginalEntries = [] });
        var service = new FakeCutLabPageService();
        await CreateController(service).Process(new CutLabRequest { DeckText = "1 Plains", CutLabStateJson = json });
        Assert.Equal(json, service.LastRequest!.CutLabStateJson);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Process_StaleOriginalEntries_NewImportClearsOriginals(bool url)
    {
        var state = new CutLabState
        {
            OriginalEntries =
            [
                new() { Name = "Sol Ring", Quantity = 1, Board = "mainboard", SetCode = "sa", CollectorNumber = "1", Category = "Ramp" },
                new() { Name = "Counterspell", Quantity = 1, Board = "sideboard", SetCode = "sb", CollectorNumber = "2", Category = "Draw" },
            ],
        };
        var service = new FakeCutLabPageService();
        await CreateController(service).Process(new CutLabRequest
        {
            DeckText = url ? "" : "1 Plains",
            DeckUrl = url ? "https://archidekt.com/decks/123" : "",
            CutLabStateJson = CutLabStateSerializer.Serialize(state),
        });
        var actual = CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson);
        Assert.Empty(actual.OriginalEntries);
    }

    [Fact]
    public void Index_ReturnsViewWithCutLabTabActive()
    {
        var controller = CreateController(new FakeCutLabPageService());

        var result = controller.Index();

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("CutLab", view.ViewName);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.Equal(DeckPageTab.CutLab, model.ActiveTab);
        Assert.NotNull(model.Request);
    }

    [Fact]
    public async Task Process_HappyPath_ReturnsMappedView()
    {
        var service = new FakeCutLabPageService
        {
            Result = new CutLabProcessResult
            {
                State = new DeckFlow.Core.CutLab.CutLabState(),
                SerializedStateJson = "{\"pool\":[]}",
                CardCount = 120,
                IsLegal = true,
                HasResult = true,
            },
        };
        var controller = CreateController(service);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await controller.Process(request);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("CutLab", view.ViewName);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.Equal(1, service.CallCount);
        Assert.Same(request, service.LastRequest);
        Assert.True(model.HasResult);
        Assert.Equal(120, model.CardCount);
        Assert.Equal("{\"pool\":[]}", model.CutLabStateJson);
    }

    [Fact]
    public async Task Process_StateOnlyRequest_RehydratesSavedScenarioBeforeProcessAsync()
    {
        var service = new StateAwareCutLabPageService();
        var controller = CreateController(service);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState(
                new CutLabDecision
                {
                    CardName = "Arcane Signet",
                    Kind = CutLabDecisionKind.Accepted,
                    Round = CutLabCutRoundEngine.Round1Key,
                    Ordinal = 1,
                }) with
            {
                Goals = new CutLabGoalSettings
                {
                    CommanderByTurn = 8,
                    EngineByTurn = 5,
                    RepresentativeLineByTurn = 6,
                },
            }),
        };

        var result = await controller.Process(request);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("CutLab", view.ViewName);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.True(model.HasResult);
        Assert.NotNull(model.Proposal);
        CutLabState restoredState = CutLabStateSerializer.Deserialize(model.CutLabStateJson);
        Assert.Equal(3, restoredState.Pool.Count);
        CutLabDecision restoredDecision = Assert.Single(restoredState.Decisions);
        Assert.Equal("Arcane Signet", restoredDecision.CardName);
        Assert.Equal(CutLabDecisionKind.Accepted, restoredDecision.Kind);
        Assert.Equal(8, restoredState.Goals.CommanderByTurn);
        Assert.Equal("Zur the Enchanter", service.LastRequest!.SelectedCommander);
        Assert.Equal(3, service.LastRequest.Bracket);
        Assert.Equal("Focused", service.LastRequest.PlayExperience);
        Assert.Contains("Commander", service.LastRequest.DeckText, StringComparison.Ordinal);
        Assert.Contains("1 Zur the Enchanter", service.LastRequest.DeckText, StringComparison.Ordinal);
        Assert.Contains("1 Arcane Signet", service.LastRequest.DeckText, StringComparison.Ordinal);
        Assert.Contains("99 Counterspell", service.LastRequest.DeckText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Process_Archetype_SavedArchetypeSurvivesNonPlanPost()
    {
        var service = new StateAwareCutLabPageService();
        var controller = CreateController(service);
        CutLabState state = CreateState() with
        {
            Intent = CreateState().Intent with
            {
                PlanProfile = new CutLabPlanProfile { Archetype = "stax" },
            },
        };
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(state),
        };

        var result = await controller.Process(request);

        var view = Assert.IsType<ViewResult>(result);
        CutLabState restoredState = CutLabStateSerializer.Deserialize(
            Assert.IsType<CutLabViewModel>(view.Model).CutLabStateJson);
        Assert.Equal("stax", restoredState.Intent.PlanProfile?.Archetype);
    }

    [Fact]
    public async Task Process_Archetype_SavedArchetypeSurvivesIntakeReprocess()
    {
        var service = new StateAwareCutLabPageService();
        var controller = CreateController(service);
        CutLabState state = CreateState() with
        {
            Intent = CreateState().Intent with
            {
                PlanProfile = new CutLabPlanProfile { Archetype = "stax" },
            },
        };
        var request = new CutLabRequest
        {
            DeckText = "1 Stasis",
            CutLabStateJson = CutLabStateSerializer.Serialize(state),
        };

        var result = await controller.Process(request);

        var view = Assert.IsType<ViewResult>(result);
        CutLabState restoredState = CutLabStateSerializer.Deserialize(
            Assert.IsType<CutLabViewModel>(view.Model).CutLabStateJson);
        Assert.Equal("stax", restoredState.Intent.PlanProfile?.Archetype);
        Assert.Equal(state.Goals, restoredState.Goals);
    }

    [Fact]
    public async Task Process_NormalImport_LeavesPostedDeckInputUntouched()
    {
        var service = new FakeCutLabPageService
        {
            Result = new CutLabProcessResult
            {
                State = new CutLabState(),
                SerializedStateJson = "{\"pool\":[]}",
                CardCount = 120,
                IsLegal = true,
                HasResult = true,
            },
        };
        var controller = CreateController(service);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "Deck\n1 Sol Ring",
            CutLabStateJson = string.Empty,
        };

        await controller.Process(request);

        Assert.Equal("Deck\n1 Sol Ring", service.LastRequest!.DeckText);
        Assert.Equal(string.Empty, service.LastRequest.CutLabStateJson);
        Assert.Equal(DeckInputSource.PasteText, service.LastRequest.DeckInputSource);
    }

    [Fact]
    public async Task Process_InvalidOperationException_ReturnsErrorView()
    {
        var controller = CreateController(new ThrowingCutLabPageService(new InvalidOperationException("Bad pool.")));

        var result = await controller.Process(new CutLabRequest());

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.Equal("Bad pool.", model.ErrorMessage);
    }

    [Fact]
    public async Task Process_OperationCanceledException_ReturnsTimeoutError()
    {
        var controller = CreateController(new ThrowingCutLabPageService(new OperationCanceledException()));

        var result = await controller.Process(new CutLabRequest());

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.Equal("The request timed out. Try again.", model.ErrorMessage);
    }

    [Fact]
    public async Task Process_UnexpectedException_PreservesPostedCutLabStateJson()
    {
        var controller = CreateController(new ThrowingCutLabPageService(new Exception("boom")));
        var request = new CutLabRequest
        {
            CutLabStateJson = "{\"pool\":[{\"name\":\"Arcane Signet\"}]}",
        };

        var result = await controller.Process(request);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.Equal(request.CutLabStateJson, model.CutLabStateJson);
        Assert.Equal("Something went wrong processing the pool. Try again.", model.ErrorMessage);
    }

    [Fact]
    public async Task Decide_Accept_MutatesStateAndReRendersViaProcessAsync()
    {
        var service = new FakeCutLabPageService
        {
            Result = new CutLabProcessResult
            {
                State = new CutLabState(),
                SerializedStateJson = "{\"pool\":[]}",
                CardCount = 100,
                HasResult = true,
            },
        };
        var controller = CreateController(service);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
            PlayExperience = "Focused",
        };

        var result = await controller.Decide(request, "Arcane Signet", CutLabDecideAction.Accept, CutLabCutRoundEngine.Round2Key);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        var updatedState = CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson);
        var accepted = Assert.Single(updatedState.Decisions);
        Assert.Equal(CutLabDecisionKind.Accepted, accepted.Kind);
        Assert.Equal(CutLabCutRoundEngine.Round2Key, accepted.Round);
        Assert.Null(accepted.CheckedCommanderThemesAvailable);
        Assert.Equal(1, service.CallCount);
        Assert.True(model.HasResult);
        Assert.Equal(3, updatedState.Pool.Count);
    }

    [Fact]
    public async Task Decide_AcceptLockedCard_ReRendersUnlockMessageWithoutRecordingDecision()
    {
        var service = new FakeCutLabPageService();
        var controller = CreateController(service);
        CutLabState unlockedState = CreateState();
        CutLabState lockedState = unlockedState with
        {
            Pool = unlockedState.Pool.Select(card => card.Name == "Arcane Signet" ? card with { IsLocked = true } : card).ToArray(),
        };
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(lockedState),
        };

        var result = await controller.Decide(request, "Arcane Signet", CutLabDecideAction.Accept, CutLabCutRoundEngine.Round2Key);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.Equal(0, service.CallCount);
        Assert.Contains("Arcane Signet", model.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains("unlock", model.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Decide_AcceptLockedCard_PreservesDecideStepOverride()
    {
        var service = new FakeCutLabPageService();
        var controller = CreateController(service);
        CutLabState unlockedState = CreateState();
        CutLabState lockedState = unlockedState with
        {
            Pool = unlockedState.Pool.Select(card => card.Name == "Arcane Signet" ? card with { IsLocked = true } : card).ToArray(),
        };
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(lockedState),
        };

        var result = await controller.Decide(request, "Arcane Signet", CutLabDecideAction.Accept, CutLabCutRoundEngine.Round2Key);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.Equal(0, service.CallCount);
        Assert.Equal(CutLabSteps.Decide, model.CurrentStepOverride);
    }

    [Fact]
    public async Task Decide_PostedThemeAvailability_PersistsOnDecision()
    {
        var service = new FakeCutLabPageService { Result = new CutLabProcessResult { State = new CutLabState() } };
        var controller = CreateController(service);
        var request = new CutLabRequest { CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()) };

        await controller.Decide(request, "Arcane Signet", CutLabDecideAction.Accept,
            CutLabCutRoundEngine.Round1Key, true);

        CutLabState state = CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson);
        Assert.True(Assert.Single(state.Decisions).CheckedCommanderThemesAvailable);
    }

    [Fact]
    public async Task Decide_Restore_RemovesAllDecisionRecordsBeforeReRender()
    {
        var service = new FakeCutLabPageService
        {
            Result = new CutLabProcessResult
            {
                State = new CutLabState(),
                SerializedStateJson = "{\"pool\":[]}",
                CardCount = 101,
                HasResult = true,
            },
        };
        var controller = CreateController(service);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState(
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
                    Kind = CutLabDecisionKind.Accepted,
                    Round = CutLabCutRoundEngine.Round1Key,
                    Ordinal = 2,
                })),
            PlayExperience = "Focused",
        };

        var result = await controller.Decide(request, "Arcane Signet", CutLabDecideAction.Restore, CutLabCutRoundEngine.Round2Key);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("CutLab", view.ViewName);
        var updatedState = CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson);
        Assert.DoesNotContain(updatedState.Decisions, decision => decision.CardName == "Arcane Signet");
    }

    [Fact]
    public async Task Decide_Undo_RemovesOnlyLatestSoftKeepBeforeRerender()
    {
        var service = new FakeCutLabPageService
        {
            Result = new CutLabProcessResult { State = new CutLabState(), SerializedStateJson = "{\"pool\":[]}", CardCount = 101, HasResult = true },
        };
        var controller = CreateController(service);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState(decisions:
            [
                new CutLabDecision { CardName = "Arcane Signet", Kind = CutLabDecisionKind.Deferred, Round = CutLabCutRoundEngine.Round1Key, Ordinal = 1 },
                new CutLabDecision { CardName = "Arcane Signet", Kind = CutLabDecisionKind.Rejected, Round = CutLabCutRoundEngine.Round2Key, Ordinal = 2 },
            ])),
            PlayExperience = "Focused",
        };

        IActionResult result = await controller.Decide(request, "Arcane Signet", CutLabDecideAction.Undo, CutLabCutRoundEngine.Round2Key);

        Assert.IsType<ViewResult>(result);
        CutLabState updated = CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson);
        CutLabDecision remaining = Assert.Single(updated.Decisions);
        Assert.Equal(CutLabDecisionKind.Deferred, remaining.Kind);
    }

    [Fact]
    public async Task Decide_InvalidPostedRoundKey_FallsBackToLatestDecisionRound()
    {
        var service = new FakeCutLabPageService
        {
            Result = new CutLabProcessResult
            {
                State = new CutLabState(),
                SerializedStateJson = "{\"pool\":[]}",
                CardCount = 101,
                HasResult = true,
            },
        };
        var controller = CreateController(service);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState(
                new CutLabDecision
                {
                    CardName = "Arcane Signet",
                    Kind = CutLabDecisionKind.Deferred,
                    Round = CutLabCutRoundEngine.Round2Key,
                    Ordinal = 1,
                })),
            PlayExperience = "Focused",
        };

        await controller.Decide(request, "Arcane Signet", CutLabDecideAction.Accept, "not-a-round");

        var updatedState = CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson);
        CutLabDecision accepted = Assert.Single(updatedState.Decisions, decision => decision.Kind == CutLabDecisionKind.Accepted);
        Assert.Equal(CutLabCutRoundEngine.Round2Key, accepted.Round);
    }

    [Fact]
    public async Task Decide_InfrastructurePostedRoundKey_PreservesInfrastructureRound()
    {
        var service = new FakeCutLabPageService
        {
            Result = new CutLabProcessResult
            {
                State = new CutLabState(),
                SerializedStateJson = "{\"pool\":[]}",
                CardCount = 101,
                HasResult = true,
            },
        };
        var controller = CreateController(service);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
            PlayExperience = "Focused",
        };

        await controller.Decide(request, "Arcane Signet", CutLabDecideAction.Accept, CutLabCutRoundEngine.InfrastructureKey);

        CutLabState updatedState = CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson);
        CutLabDecision accepted = Assert.Single(updatedState.Decisions, decision => decision.Kind == CutLabDecisionKind.Accepted);
        Assert.Equal(CutLabCutRoundEngine.InfrastructureKey, accepted.Round);
    }

    [Fact]
    public async Task Decide_StateOnlyRequest_ReconstructsIntakeAndRendersWorkspace()
    {
        var service = new StateAwareCutLabPageService();
        var controller = CreateController(service);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
        };

        var result = await controller.Decide(request, "Arcane Signet", CutLabDecideAction.Accept, CutLabCutRoundEngine.Round1Key);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("CutLab", view.ViewName);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.True(model.HasResult);
        Assert.NotNull(model.Proposal);
        Assert.Single(model.CutsMade);
        Assert.Equal("Zur the Enchanter", service.LastRequest!.SelectedCommander);
        Assert.Equal(3, service.LastRequest.Bracket);
        Assert.Equal("Focused", service.LastRequest.PlayExperience);
        Assert.Contains("Commander", service.LastRequest.DeckText, StringComparison.Ordinal);
        Assert.Contains("1 Zur the Enchanter", service.LastRequest.DeckText, StringComparison.Ordinal);
        Assert.Contains("1 Arcane Signet", service.LastRequest.DeckText, StringComparison.Ordinal);
        Assert.Contains("99 Counterspell", service.LastRequest.DeckText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Decide_StateOnlyRequest_RestoresPlanProfileSelectionsOntoRequest()
    {
        var service = new StateAwareCutLabPageService();
        var controller = CreateController(service);
        CutLabState baseState = CreateState();
        CutLabState state = baseState with
        {
            Intent = baseState.Intent with
            {
                PlanProfile = new CutLabPlanProfile
                {
                    GenericStrategies = ["combo", "control"],
                    CommanderThemes =
                    [
                        new CutLabCommanderTheme { Slug = "flicker", DisplayName = "Flicker", DeckCount = 120 },
                    ],
                },
            },
        };
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(state),
        };

        await controller.Decide(request, "Arcane Signet", CutLabDecideAction.Accept, CutLabCutRoundEngine.Round1Key);

        Assert.Equal(["combo", "control"], service.LastRequest!.PlanStrategies);
        Assert.Equal(["flicker"], service.LastRequest.PlanThemes);
    }

    [Fact]
    public async Task Decide_StateOnlyRequest_NullPlanProfileRestoresEmptyPlanSelections()
    {
        var service = new StateAwareCutLabPageService();
        var controller = CreateController(service);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
        };

        await controller.Decide(request, "Arcane Signet", CutLabDecideAction.Accept, CutLabCutRoundEngine.Round1Key);

        Assert.Empty(service.LastRequest!.PlanStrategies);
        Assert.Empty(service.LastRequest.PlanThemes);
    }

    [Fact]
    public async Task PlanApply_PostedSelections_PreservesPostedSelectionsInsteadOfPriorState()
    {
        var service = new StateAwareCutLabPageService();
        var controller = CreateController(service);
        CutLabState baseState = CreateState();
        CutLabState state = baseState with
        {
            Intent = baseState.Intent with
            {
                PlanProfile = new CutLabPlanProfile
                {
                    GenericStrategies = ["control"],
                    CommanderThemes = [new CutLabCommanderTheme { Slug = "flicker", DisplayName = "Flicker" }],
                },
            },
        };
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(state),
            PlanStrategies = ["combo"],
            PlanThemes = ["tokens"],
        };

        var result = await controller.PlanApply(request);

        Assert.Equal(["combo"], service.LastRequest!.PlanStrategies);
        Assert.Equal(["tokens"], service.LastRequest.PlanThemes);
        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.Contains(model.PlanPanel.StrategyRows, row => row.Slug == "combo" && row.IsChecked);
        Assert.Contains(model.PlanPanel.ThemeRows, row => row.Slug == "tokens" && row.IsChecked);
    }

    [Fact]
    public async Task PlanApply_PostedSelections_RoundTripIntoReRenderedState()
    {
        var service = new StateAwareCutLabPageService();
        var controller = CreateController(service);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
            PlanStrategies = ["combo"],
            PlanThemes = ["tokens"],
        };

        var result = await controller.PlanApply(request);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.Equal(CutLabSteps.Plan, model.CurrentStepOverride);
        CutLabState restoredState = CutLabStateSerializer.Deserialize(model.CutLabStateJson);
        Assert.Equal(["combo"], restoredState.Intent.PlanProfile!.GenericStrategies);
        Assert.Equal(["tokens"], restoredState.Intent.PlanProfile.CommanderThemes.Select(theme => theme.Slug));
    }

    [Fact]
    public async Task PlanApply_Archetype_EmptyFormValue_ClearsSavedArchetype()
    {
        var service = new StateAwareCutLabPageService();
        var controller = CreateController(service);
        controller.ControllerContext.HttpContext.Request.ContentType = "application/x-www-form-urlencoded";
        controller.ControllerContext.HttpContext.Request.Form = new FormCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues> { ["PlanArchetype"] = string.Empty });
        CutLabState baseState = CreateState();
        var request = new CutLabRequest { CutLabStateJson = CutLabStateSerializer.Serialize(baseState with { Intent = baseState.Intent with { PlanProfile = new CutLabPlanProfile { Archetype = "stax" } } }) };

        await controller.PlanApply(request);

        Assert.Null(service.LastRequest!.PlanArchetype);
    }

    [Fact]
    public async Task PlanApply_Archetype_KeyAbsent_KeepsSavedArchetype()
    {
        var service = new StateAwareCutLabPageService();
        var controller = CreateController(service);
        controller.ControllerContext.HttpContext.Request.ContentType = "application/x-www-form-urlencoded";
        controller.ControllerContext.HttpContext.Request.Form = new FormCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>());
        CutLabState baseState = CreateState();
        var request = new CutLabRequest { CutLabStateJson = CutLabStateSerializer.Serialize(baseState with { Intent = baseState.Intent with { PlanProfile = new CutLabPlanProfile { Archetype = "stax" } } }) };

        await controller.PlanApply(request);

        Assert.Equal("stax", service.LastRequest!.PlanArchetype);
    }

    [Fact]
    public async Task PlanApply_Archetype_KeyAbsentWithDeckInput_KeepsSavedArchetype()
    {
        var service = new StateAwareCutLabPageService();
        var controller = CreateController(service);
        controller.ControllerContext.HttpContext.Request.ContentType = "application/x-www-form-urlencoded";
        controller.ControllerContext.HttpContext.Request.Form = new FormCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>());
        CutLabState baseState = CreateState();
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(baseState with { Intent = baseState.Intent with { PlanProfile = new CutLabPlanProfile { Archetype = "stax" } } }),
            DeckText = "1 Arcane Signet",
        };

        await controller.PlanApply(request);

        Assert.Equal("stax", service.LastRequest!.PlanArchetype);
    }

    [Fact]
    public async Task PlanApply_Success_ReturnsPlanStepOverride()
    {
        var service = new StateAwareCutLabPageService();
        var controller = CreateController(service);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
        };

        var result = await controller.PlanApply(request);

        var model = Assert.IsType<CutLabViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(CutLabSteps.Plan, model.CurrentStepOverride);
    }

    [Fact]
    public async Task Process_WithDeckTextAndPriorState_BackfillsPlanSelectionsFromState()
    {
        var service = new StateAwareCutLabPageService();
        var controller = CreateController(service);
        CutLabState baseState = CreateState();
        CutLabState state = baseState with
        {
            Intent = baseState.Intent with
            {
                PlanProfile = new CutLabPlanProfile { GenericStrategies = ["combo"] },
            },
        };

        await controller.Process(new CutLabRequest { DeckText = "1 Zur the Enchanter", CutLabStateJson = CutLabStateSerializer.Serialize(state) });

        Assert.Equal(["combo"], service.LastRequest!.PlanStrategies);
    }

    [Fact]
    public async Task Process_WithDeckTextAndPostedPlanSelections_PreservesPostedSelectionsInsteadOfBackfilling()
    {
        var service = new StateAwareCutLabPageService();
        var controller = CreateController(service);
        CutLabState baseState = CreateState();
        CutLabState state = baseState with
        {
            Intent = baseState.Intent with
            {
                PlanProfile = new CutLabPlanProfile { GenericStrategies = ["control"] },
            },
        };
        var request = new CutLabRequest
        {
            DeckText = "1 Zur the Enchanter",
            CutLabStateJson = CutLabStateSerializer.Serialize(state),
            PlanStrategies = ["combo"],
        };

        await controller.Process(request);

        Assert.Equal(["combo"], service.LastRequest!.PlanStrategies);
    }

    [Fact]
    public async Task Process_WithBlankPlansAndPriorState_PreservesPrimaryAndSecondaryPlans()
    {
        var service = new StateAwareCutLabPageService();
        var controller = CreateController(service);
        CutLabState baseState = CreateState();
        CutLabState state = baseState with
        {
            Intent = baseState.Intent with { PrimaryPlan = "Combo finish", SecondaryPlan = "Control backup" },
        };

        await controller.Process(new CutLabRequest { DeckText = "1 Zur the Enchanter", CutLabStateJson = CutLabStateSerializer.Serialize(state) });

        Assert.Equal("Combo finish", service.LastRequest!.PrimaryPlan);
        Assert.Equal("Control backup", service.LastRequest.SecondaryPlan);
    }

    [Fact]
    public async Task RestartRounds_RemovesRejectedOrDeferredDecisionsFromAllFourRoundsBeforeReRender()
    {
        var service = new StateAwareCutLabPageService();
        var controller = CreateController(service);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState(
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
                })),
        };

        var result = await controller.RestartRounds(request);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("CutLab", view.ViewName);
        CutLabState updatedState = CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson);
        Assert.DoesNotContain(updatedState.Decisions, decision => decision.CardName == "Round 1 Rejected");
        Assert.DoesNotContain(updatedState.Decisions, decision => decision.CardName == "Round 2 Deferred");
        Assert.Contains(updatedState.Decisions, decision => decision.CardName == "Round 1 Accepted" && decision.Kind == CutLabDecisionKind.Accepted);
        Assert.DoesNotContain(updatedState.Decisions, decision => decision.CardName == "Round 3 Rejected");
        Assert.DoesNotContain(updatedState.Decisions, decision => decision.CardName == "Round 4 Rejected");
        Assert.Contains(updatedState.Decisions, decision => decision.CardName == "Second Pass Deferred" && decision.Round == CutLabCutRoundEngine.SecondPassDeferredKey);
        Assert.DoesNotContain(updatedState.Decisions, decision => decision.CardName == "Second Pass Rejected" && decision.Round == CutLabCutRoundEngine.SecondPassRejectedKey);
        Assert.Contains(updatedState.Decisions, decision => decision.CardName == "Whatif Deferred" && decision.Round == CutLabCutRoundEngine.WhatifSwapKey);
    }

    [Fact]
    public async Task Decide_RequiresFeatureGateAndAntiforgery_AndReturnsErrorViewForMissingState()
    {
        var method = typeof(CutLabController).GetMethod(nameof(CutLabController.Decide));

        Assert.NotNull(method);
        Assert.NotNull(method!.GetCustomAttributes(typeof(FeatureFlagGateAttribute), inherit: true).SingleOrDefault());
        Assert.NotNull(method.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), inherit: true).SingleOrDefault());

        var controller = CreateController(new FakeCutLabPageService());

        var result = await controller.Decide(new CutLabRequest(), "Arcane Signet", CutLabDecideAction.Accept, CutLabCutRoundEngine.Round1Key);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.Equal("Couldn't recalculate this cut — nothing changed. Try again.", model.ErrorMessage);
    }

    [Fact]
    public void RoleOverride_RequiresFeatureGateAndAntiforgery()
    {
        var method = typeof(CutLabController).GetMethod(nameof(CutLabController.RoleOverride));

        Assert.NotNull(method);
        Assert.NotNull(method!.GetCustomAttributes(typeof(FeatureFlagGateAttribute), inherit: true).SingleOrDefault());
        Assert.NotNull(method.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), inherit: true).SingleOrDefault());
    }

    [Fact]
    public async Task RoleOverride_BlankState_ReturnsNoChangeMessage()
    {
        var controller = CreateController(new FakeCutLabPageService());

        var result = await controller.RoleOverride(new CutLabRequest(), "Arcane Signet", "draw", CutLabRoleOverrideOperation.Add);

        var model = Assert.IsType<CutLabViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(CutLabMessages.NoChangeMessage, model.ErrorMessage);
    }

    [Fact]
    public async Task RoleOverride_Add_RehydratesStateAndRerenders()
    {
        var service = new FakeCutLabPageService();
        var controller = CreateController(service);
        var request = new CutLabRequest { CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()) };

        var result = await controller.RoleOverride(request, "Arcane Signet", "draw", CutLabRoleOverrideOperation.Add);

        Assert.Equal("CutLab", Assert.IsType<ViewResult>(result).ViewName);
        CutLabRoleOverride roleOverride = Assert.Single(CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson).RoleOverrides);
        Assert.Equal("Arcane Signet", roleOverride.Name);
        Assert.Equal(["draw"], roleOverride.Added);
    }

    [Fact]
    public async Task RoleOverride_CommanderRefusal_RerendersErrorWithoutOverride()
    {
        var service = new FakeCutLabPageService();
        var controller = CreateController(service);
        var request = new CutLabRequest { CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()) };

        var result = await controller.RoleOverride(request, "Atraxa, Praetors' Voice", "draw", CutLabRoleOverrideOperation.Add);

        var model = Assert.IsType<CutLabViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.NotNull(model.ErrorMessage);
        Assert.Empty(CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson).RoleOverrides);
    }

    [Fact]
    public async Task RestartRounds_PreservesRoleOverrides()
    {
        var service = new StateAwareCutLabPageService();
        var controller = CreateController(service);
        var state = CreateState() with
        {
            RoleOverrides = [new CutLabRoleOverride { Name = "Arcane Signet", Added = ["draw"] }],
        };

        await controller.RestartRounds(new CutLabRequest { CutLabStateJson = CutLabStateSerializer.Serialize(state) });

        CutLabRoleOverride roleOverride = Assert.Single(CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson).RoleOverrides);
        Assert.Equal("Arcane Signet", roleOverride.Name);
        Assert.Equal(["draw"], roleOverride.Added);
    }

    [Fact]
    public async Task Adjust_RequiresFeatureGateAndAntiforgery_AndReturnsErrorViewForMissingState()
    {
        var method = typeof(CutLabController).GetMethod(nameof(CutLabController.Adjust));

        Assert.NotNull(method);
        Assert.NotNull(method!.GetCustomAttributes(typeof(FeatureFlagGateAttribute), inherit: true).SingleOrDefault());
        Assert.NotNull(method.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), inherit: true).SingleOrDefault());

        var controller = CreateController(new FakeCutLabPageService());

        var result = await controller.Adjust(new CutLabRequest(), "Island", 2, true);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.Equal(CutLabMessages.NoChangeMessage, model.ErrorMessage);
    }

    // Why: Removing one lowercase typed basic must rerender eleven copies rather than collapse to one.
    [Fact]
    public async Task Adjust_RemoveOneCopyOfLowercaseTypedBasic_RerendersElevenCopies()
    {
        CutLabState baseState = CreateAdjustmentState();
        CutLabState state = baseState with
        {
            Pool = [.. baseState.Pool, new CutLabPoolCard { Name = "plains", Quantity = 12, TypeLine = "Basic Land — Plains" }],
        };
        int before = CutLabWorkingList.Derive(state.Pool, state.Decisions, state.QuantityAdjustments).Sum(c => c.Quantity);
        var service = new AdjustmentStateAwareCutLabPageService();
        var controller = CreateController(service);
        var request = new CutLabRequest { CutLabStateJson = CutLabStateSerializer.Serialize(state) };

        var result = await controller.Adjust(request, "plains", -1, false);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("CutLab", view.ViewName);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.Equal(before - 1, model.CardCount);
        CutLabState updatedState = CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson);
        CutLabQuantityAdjustment adjustment = Assert.Single(updatedState.QuantityAdjustments);
        Assert.Equal("plains", adjustment.Name);
        Assert.Equal(-1, adjustment.Delta);
    }

    [Fact]
    public async Task Adjust_AddBasic_RehydratesStateAndRerendersUpdatedCount()
    {
        var service = new AdjustmentStateAwareCutLabPageService();
        var controller = CreateController(service);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateAdjustmentState()),
        };

        var result = await controller.Adjust(request, "Island", 2, true);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("CutLab", view.ViewName);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        CutLabState updatedState = CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson);
        CutLabQuantityAdjustment adjustment = Assert.Single(updatedState.QuantityAdjustments);
        Assert.Equal("Island", adjustment.Name);
        Assert.Equal(2, adjustment.Delta);
        Assert.True(adjustment.IsAddedBasic);
        Assert.Equal(100, model.CardCount);
        Assert.True(model.HasResult);
    }

    [Fact]
    public async Task Goals_PostedCommanderTurn_UpdatesStateAndGoalRow()
    {
        var service = new GoalStateAwareCutLabPageService();
        var controller = CreateController(service);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
            GoalCommanderByTurn = 6,
        };

        var result = await controller.Goals(request);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        CutLabState updatedState = CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson);
        Assert.Equal(6, updatedState.Goals.CommanderByTurn);
        Assert.Equal(CutLabSteps.Goals, model.CurrentStepOverride);
        CutLabGoalRowView commanderRow = Assert.Single(model.GoalRows, row => row.Kind == CutLabMetricKind.CommanderByTurn);
        Assert.Equal(6, commanderRow.TurnValue);
        Assert.Equal("Commander by turn 6", commanderRow.Label);
    }

    [Theory]
    [InlineData(6, 5, true)]
    [InlineData(5, 5, false)]
    public async Task Goals_PostedArchetypeDefaults_MarksOnlyChangedGoalsCustomized(int priorTurn, int postedTurn, bool expected)
    {
        var service = new GoalStateAwareCutLabPageService();
        var controller = CreateController(service);
        CutLabState state = CreateState() with
        {
            Goals = new CutLabGoalSettings { CommanderByTurn = 2, EngineByTurn = 3, RepresentativeLineByTurn = priorTurn },
            GoalsCustomized = false,
        };

        await controller.Goals(new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(state),
            GoalPlanByTurn = postedTurn,
        });

        CutLabState updatedState = CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson);
        Assert.Equal(postedTurn, updatedState.Goals.RepresentativeLineByTurn);
        Assert.Equal(expected, updatedState.GoalsCustomized);
    }

    [Fact]
    public async Task Goals_Success_ReturnsGoalsStepOverride()
    {
        var service = new GoalStateAwareCutLabPageService();
        var controller = CreateController(service);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
        };

        var result = await controller.Goals(request);

        var model = Assert.IsType<CutLabViewModel>(Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(CutLabSteps.Goals, model.CurrentStepOverride);
    }

    [Fact]
    public async Task Goals_OutOfRangeTurn_ClampsToFifteen()
    {
        var service = new GoalStateAwareCutLabPageService();
        var controller = CreateController(service);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
            GoalCommanderByTurn = 99,
        };

        await controller.Goals(request);

        CutLabState updatedState = CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson);
        Assert.Equal(15, updatedState.Goals.CommanderByTurn);
    }

    [Fact]
    public async Task Goals_OmittedField_PreservesPriorTurn()
    {
        var service = new GoalStateAwareCutLabPageService();
        var controller = CreateController(service);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState() with
            {
                Goals = new CutLabGoalSettings
                {
                    CommanderByTurn = 8,
                    EngineByTurn = 4,
                    RepresentativeLineByTurn = 5,
                },
            }),
            GoalEngineByTurn = 7,
        };

        await controller.Goals(request);

        CutLabState updatedState = CutLabStateSerializer.Deserialize(service.LastRequest!.CutLabStateJson);
        Assert.Equal(8, updatedState.Goals.CommanderByTurn);
        Assert.Equal(7, updatedState.Goals.EngineByTurn);
        Assert.Equal(5, updatedState.Goals.RepresentativeLineByTurn);
    }

    [Fact]
    public async Task Export_RehydratesStateAndAttachesExportViewModel()
    {
        var service = new StateAwareCutLabPageService();
        var exportService = new FakeExportService
        {
            View = new CutLabExportView
            {
                HasExport = true,
                CountOk = true,
                MoxfieldFullListText = "1 Arcane Signet",
            },
        };
        var controller = CreateController(service, exportService: exportService);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
        };

        var result = await controller.Export(request);

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.True(model.Export.HasExport);
        Assert.Equal("1 Arcane Signet", model.Export.MoxfieldFullListText);
        Assert.NotNull(exportService.LastState);
        Assert.Equal("Zur the Enchanter", exportService.LastState!.Commander);
        Assert.Equal("Focused", service.LastRequest!.PlayExperience);
    }

    [Fact]
    public async Task Export_OffCountStillReturnsCutLabViewWithHardBlockPanel()
    {
        var service = new StateAwareCutLabPageService();
        var exportService = new FakeExportService
        {
            View = new CutLabExportView
            {
                HasExport = true,
                CountOk = false,
                OffCount = 2,
                HardBlock = true,
            },
        };
        var controller = CreateController(service, exportService: exportService);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()),
        };

        var result = await controller.Export(request);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("CutLab", view.ViewName);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.True(model.Export.HasExport);
        Assert.True(model.Export.HardBlock);
        Assert.Equal(2, model.Export.OffCount);
    }

    [Fact]
    public async Task Whatif_Preview_RendersDeltaRowsWithoutMutatingPersistedState()
    {
        var service = new WhatifStateAwareCutLabPageService();
        var previewService = new FakeCutLabWhatifService
        {
            Preview = new CutLabWhatifPreview
            {
                CardOut = "Arcane Signet",
                CardIn = "Counterspell",
                ChangedFamilyCount = 1,
                Deltas =
                [
                    new CutLabMetricDelta
                    {
                        Kind = CutLabMetricKind.CommanderByTurn,
                        Family = CutLabMetricFamily.CategoryByTurn,
                        Label = "Commander by turn 3",
                        Before = 57,
                        After = 61,
                        Delta = 4,
                        Unit = CutLabMetricUnit.Percent,
                        Direction = CutLabMetricDirection.Up,
                        IsMeaningful = true,
                    },
                ],
            },
        };
        var controller = CreateController(service, previewService);
        var originalStateJson = CutLabStateSerializer.Serialize(CreateState(
            new CutLabDecision
            {
                CardName = "Counterspell",
                Kind = CutLabDecisionKind.Accepted,
                Round = CutLabCutRoundEngine.Round1Key,
                Ordinal = 1,
            }));
        var request = new CutLabRequest
        {
            CutLabStateJson = originalStateJson,
        };

        var result = await controller.Whatif(request, "Arcane Signet", "Counterspell", "preview");

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.True(model.Whatif.HasPreview);
        Assert.Equal("Arcane Signet", model.Whatif.CardOut);
        Assert.Equal("Counterspell", model.Whatif.CardIn);
        Assert.Single(model.Whatif.DeltaRows);
        Assert.Equal(originalStateJson, service.LastRequest!.CutLabStateJson);
        CutLabState updatedState = CutLabStateSerializer.Deserialize(service.LastRequest.CutLabStateJson);
        Assert.Single(updatedState.Decisions);
    }

    [Fact]
    public async Task Whatif_Preview_WhenValidationRejectsLockedCardOut_RerendersNoChange()
    {
        var service = new WhatifStateAwareCutLabPageService();
        var whatifService = new FakeCutLabWhatifService
        {
            TryValidateSwapHandler = (CutLabState _, string _, string _, out string? error) =>
            {
                error = CutLabMessages.NoChangeMessage;
                return false;
            },
        };
        var controller = CreateController(service, whatifService);
        var originalStateJson = CutLabStateSerializer.Serialize(CreateState(
            new CutLabDecision
            {
                CardName = "Counterspell",
                Kind = CutLabDecisionKind.Accepted,
                Round = CutLabCutRoundEngine.Round1Key,
                Ordinal = 1,
            }));
        var request = new CutLabRequest
        {
            CutLabStateJson = originalStateJson,
        };

        var result = await controller.Whatif(request, "Locked Card", "Counterspell", "preview");

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.Equal(CutLabMessages.NoChangeMessage, model.ErrorMessage);
        Assert.Equal(originalStateJson, service.LastRequest!.CutLabStateJson);
    }

    [Fact]
    public async Task Whatif_Preview_WhenValidationRejectsCommanderCardOut_RerendersNoChange()
    {
        var service = new WhatifStateAwareCutLabPageService();
        var whatifService = new FakeCutLabWhatifService
        {
            TryValidateSwapHandler = (CutLabState _, string _, string _, out string? error) =>
            {
                error = CutLabMessages.NoChangeMessage;
                return false;
            },
        };
        var controller = CreateController(service, whatifService);
        var originalStateJson = CutLabStateSerializer.Serialize(CreateState(
            new CutLabDecision
            {
                CardName = "Counterspell",
                Kind = CutLabDecisionKind.Accepted,
                Round = CutLabCutRoundEngine.Round1Key,
                Ordinal = 1,
            }));
        var request = new CutLabRequest
        {
            CutLabStateJson = originalStateJson,
        };

        var result = await controller.Whatif(request, "Zur the Enchanter", "Counterspell", "preview");

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.Equal(CutLabMessages.NoChangeMessage, model.ErrorMessage);
        Assert.Equal(originalStateJson, service.LastRequest!.CutLabStateJson);
    }

    [Fact]
    public async Task Whatif_Preview_UsesSharedServiceWithoutResolveSingleCalls()
    {
        CutLabState state = CreateState(
            new CutLabDecision
            {
                CardName = "Counterspell",
                Kind = CutLabDecisionKind.Accepted,
                Round = CutLabCutRoundEngine.Round1Key,
                Ordinal = 1,
            }) with
        {
            Goals = new CutLabGoalSettings
            {
                CommanderByTurn = 7,
            },
        };
        var service = new WhatifStateAwareCutLabPageService();
        CutLabResolvedCardCache resolvedCardCache = new();
        FakeAnalysisContextBuilder contextBuilder = new();
        contextBuilder.SeedFullPool(state.Pool);
        ThrowingResolver resolver = new();
        CutLabSimulationService simulationService = new(
            resolvedCardCache,
            new CutLabDeltaCache(),
            resolver,
            NullLogger<CutLabSimulationService>.Instance,
            BuildWhatifSnapshot);
        ICutLabWhatifService whatifService = new CutLabWhatifService(
            simulationService,
            contextBuilder,
            resolvedCardCache);
        var controller = CreateController(service, whatifService);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(state),
        };

        var result = await controller.Whatif(request, "Arcane Signet", "Counterspell", "preview");

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.True(model.Whatif.HasPreview);
        Assert.Equal(0, resolver.ResolveSingleCalls);
        Assert.Contains(model.Whatif.DeltaRows, row => row.MetricLabel == "Commander by turn 7");
    }

    [Fact]
    public async Task Whatif_Keep_WhenServiceApplies_RerendersViaPageService()
    {
        var service = new WhatifStateAwareCutLabPageService();
        var committedState = CreateState(
            new CutLabDecision
            {
                CardName = "Arcane Signet",
                Kind = CutLabDecisionKind.Accepted,
                Round = CutLabCutRoundEngine.WhatifSwapKey,
                Ordinal = 2,
            });
        var whatifService = new FakeCutLabWhatifService
        {
            CommitResultFactory = (_, _, _) => new CutLabWhatifCommitResult
            {
                Applied = true,
                State = committedState,
                CardOut = "Arcane Signet",
                CardIn = "Counterspell",
            },
        };
        var controller = CreateController(service, whatifService);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState(
                new CutLabDecision
                {
                    CardName = "Counterspell",
                    Kind = CutLabDecisionKind.Accepted,
                    Round = CutLabCutRoundEngine.Round1Key,
                    Ordinal = 1,
                })),
        };

        var result = await controller.Whatif(request, "Arcane Signet", "Counterspell", "keep");

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.True(model.HasResult);
        Assert.Equal(CutLabStateSerializer.Serialize(committedState), service.LastRequest!.CutLabStateJson);
        Assert.Contains("1 Arcane Signet", service.LastRequest.DeckText, StringComparison.Ordinal);
        Assert.Contains("99 Counterspell", service.LastRequest.DeckText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Whatif_Keep_WhenServiceReturnsNotApplied_RerendersWithErrorAndUnchangedState()
    {
        var service = new WhatifStateAwareCutLabPageService();
        var whatifService = new FakeCutLabWhatifService
        {
            CommitResultFactory = (state, _, _) => new CutLabWhatifCommitResult
            {
                Applied = false,
                State = state,
                ErrorMessage = CutLabMessages.NoChangeMessage,
            },
        };
        var controller = CreateController(service, whatifService);
        var originalStateJson = CutLabStateSerializer.Serialize(CreateState(
            new CutLabDecision
            {
                CardName = "Counterspell",
                Kind = CutLabDecisionKind.Accepted,
                Round = CutLabCutRoundEngine.Round1Key,
                Ordinal = 1,
            }));
        var request = new CutLabRequest
        {
            CutLabStateJson = originalStateJson,
        };

        var result = await controller.Whatif(request, "Arcane Signet", "Counterspell", "keep");

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.Equal(CutLabMessages.NoChangeMessage, model.ErrorMessage);
        Assert.Equal(originalStateJson, service.LastRequest!.CutLabStateJson);
    }

    [Fact]
    public async Task Whatif_Keep_WhenPageServiceThrowsInvalidOperation_SurfacesRealMessage()
    {
        var service = new ThrowingCutLabPageService(new InvalidOperationException("boom"));
        var whatifService = new FakeCutLabWhatifService
        {
            CommitResultFactory = (state, _, _) => new CutLabWhatifCommitResult
            {
                Applied = true,
                State = state,
                CardOut = "Arcane Signet",
                CardIn = "Counterspell",
            },
        };
        var controller = CreateController(service, whatifService);
        var request = new CutLabRequest
        {
            CutLabStateJson = CutLabStateSerializer.Serialize(CreateState(
                new CutLabDecision
                {
                    CardName = "Counterspell",
                    Kind = CutLabDecisionKind.Accepted,
                    Round = CutLabCutRoundEngine.Round1Key,
                    Ordinal = 1,
                })),
        };

        var result = await controller.Whatif(request, "Arcane Signet", "Counterspell", "keep");

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<CutLabViewModel>(view.Model);
        Assert.Equal("boom", model.ErrorMessage);
    }

    [Theory]
    [InlineData("PlanApply", CutLabSteps.Plan)]
    [InlineData("Decide", CutLabSteps.Decide)]
    [InlineData("Adjust", CutLabSteps.Decide)]
    [InlineData("RoleOverride", CutLabSteps.Plan)]
    [InlineData("RestartRounds", CutLabSteps.Decide)]
    [InlineData("Goals", CutLabSteps.Goals)]
    [InlineData("Export", CutLabSteps.Export)]
    [InlineData("Whatif", CutLabSteps.Goals)]
    public async Task Mutation_MissingState_PreservesOwningStep(string action, int expectedStep)
    {
        var controller = CreateController(new FakeCutLabPageService());
        var response = await InvokeMutationAsync(controller, action, new CutLabRequest());
        var model = Assert.IsType<CutLabViewModel>(Assert.IsType<ViewResult>(response).Model);
        Assert.Equal(expectedStep, model.CurrentStepOverride);
    }

    private static Task<IActionResult> InvokeMutationAsync(CutLabController controller, string action, CutLabRequest request) => action switch
    {
        "PlanApply" => controller.PlanApply(request),
        "Decide" => controller.Decide(request, "Arcane Signet", CutLabDecideAction.Accept),
        "Adjust" => controller.Adjust(request, "Arcane Signet", -1, false),
        "RoleOverride" => controller.RoleOverride(request, "Arcane Signet", "draw", CutLabRoleOverrideOperation.Add),
        "RestartRounds" => controller.RestartRounds(request),
        "Goals" => controller.Goals(request),
        "Export" => controller.Export(request),
        "Whatif" => controller.Whatif(request, "Arcane Signet", "Plains", "preview"),
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    [Theory]
    [InlineData("Decide", CutLabSteps.Decide)]
    [InlineData(null, CutLabSteps.Plan)]
    [InlineData("bogus", CutLabSteps.Plan)]
    [InlineData("3", CutLabSteps.Plan)]
    public async Task RoleOverride_InvalidRequest_ValidatesOriginBeforeEarlyExit(string? origin, int expectedStep)
    {
        var controller = CreateController(new FakeCutLabPageService());
        var response = await controller.RoleOverride(new CutLabRequest(), "", null, CutLabRoleOverrideOperation.Add, origin);
        var model = Assert.IsType<CutLabViewModel>(Assert.IsType<ViewResult>(response).Model);
        Assert.Equal(expectedStep, model.CurrentStepOverride);
    }

    [Theory]
    [InlineData("PlanApply", CutLabSteps.Plan)]
    [InlineData("Decide", CutLabSteps.Decide)]
    [InlineData("Adjust", CutLabSteps.Decide)]
    [InlineData("RoleOverride", CutLabSteps.Plan)]
    [InlineData("RestartRounds", CutLabSteps.Decide)]
    [InlineData("Goals", CutLabSteps.Goals)]
    [InlineData("Export", CutLabSteps.Export)]
    [InlineData("Whatif", CutLabSteps.Goals)]
    public async Task Mutation_ExceptionFallback_PreservesOwningStep(string action, int expectedStep)
    {
        foreach (Exception error in new Exception[] { new InvalidOperationException("Bad pool."), new OperationCanceledException(), new Exception("boom") })
        {
            var controller = CreateController(new ThrowingCutLabPageService(error));
            var request = new CutLabRequest { CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()) };
            var response = await InvokeMutationAsync(controller, action, request);
            var model = Assert.IsType<CutLabViewModel>(Assert.IsType<ViewResult>(response).Model);
            Assert.Equal(expectedStep, model.CurrentStepOverride);
        }
    }

    [Theory]
    [InlineData("PlanApply", CutLabSteps.Plan)]
    [InlineData("Decide", CutLabSteps.Decide)]
    [InlineData("Adjust", CutLabSteps.Decide)]
    [InlineData("RoleOverride", CutLabSteps.Plan)]
    [InlineData("RestartRounds", CutLabSteps.Decide)]
    [InlineData("Goals", CutLabSteps.Goals)]
    [InlineData("Export", CutLabSteps.Export)]
    [InlineData("Whatif", CutLabSteps.Goals)]
    public async Task Mutation_ValidState_PreservesOwningStep(string action, int expectedStep)
    {
        var controller = CreateController(new FakeCutLabPageService());
        var request = new CutLabRequest { CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()) };
        var response = await InvokeMutationAsync(controller, action, request);
        var model = Assert.IsType<CutLabViewModel>(Assert.IsType<ViewResult>(response).Model);
        Assert.Equal(expectedStep, model.CurrentStepOverride);
    }

    [Theory]
    [InlineData("Decide", CutLabSteps.Decide, false)]
    [InlineData(null, CutLabSteps.Plan, false)]
    [InlineData("bogus", CutLabSteps.Plan, false)]
    [InlineData("Decide", CutLabSteps.Decide, true)]
    public async Task RoleOverride_StatefulPost_PreservesValidatedOrigin(string? origin, int expectedStep, bool throws)
    {
        ICutLabPageService service = throws ? new ThrowingCutLabPageService(new OperationCanceledException()) : new FakeCutLabPageService();
        var controller = CreateController(service);
        var request = new CutLabRequest { CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()) };
        var response = await controller.RoleOverride(request, "Arcane Signet", "draw", CutLabRoleOverrideOperation.Add, origin);
        var model = Assert.IsType<CutLabViewModel>(Assert.IsType<ViewResult>(response).Model);
        Assert.Equal(expectedStep, model.CurrentStepOverride);
    }

    private static CutLabController CreateController(
        ICutLabPageService service,
        ICutLabWhatifService? whatifService = null,
        ICutLabExportService? exportService = null,
        ICutLabRoleEditService? roleEditService = null) =>
        new(service, whatifService ?? new FakeCutLabWhatifService(), exportService ?? new FakeExportService(), roleEditService ?? new CutLabRoleEditService(new CutLabRoleEditServiceTests.CountingSimulationService(), Microsoft.Extensions.Logging.Abstractions.NullLogger<CutLabRoleEditService>.Instance), new FakeLogger<CutLabController>())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext(),
            },
        };

    [Fact]
    public async Task RoleOverride_ChangedEdit_PostsInLoopBaselineToProcessAsync()
    {
        var page = new FakeCutLabPageService();
        var simulation = new CutLabRoleEditServiceTests.CountingSimulationService();
        var editor = new CutLabRoleEditService(simulation, Microsoft.Extensions.Logging.Abstractions.NullLogger<CutLabRoleEditService>.Instance);
        var controller = CreateController(page, roleEditService: editor);
        var request = new CutLabRequest { CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()) };
        var response = await controller.RoleOverride(request, "Arcane Signet", "draw", CutLabRoleOverrideOperation.Add);
        var state = CutLabStateSerializer.Deserialize(page.LastRequest!.CutLabStateJson);
        Assert.Equal(4000, Assert.Single(simulation.Calls).Trials);
        Assert.Equal(["draw"], Assert.Single(state.RoleOverrides).Added);
        Assert.NotNull(state.BaselineSnapshot);
    }

    [Fact]
    public async Task RoleOverride_CommanderRefusal_DoesNotSimulate()
    {
        var page = new FakeCutLabPageService();
        var simulation = new CutLabRoleEditServiceTests.CountingSimulationService();
        var editor = new CutLabRoleEditService(simulation, Microsoft.Extensions.Logging.Abstractions.NullLogger<CutLabRoleEditService>.Instance);
        var controller = CreateController(page, roleEditService: editor);
        var request = new CutLabRequest { CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()) };
        var response = await controller.RoleOverride(request, "Zur the Enchanter", "draw", CutLabRoleOverrideOperation.Add);
        var state = CutLabStateSerializer.Deserialize(page.LastRequest!.CutLabStateJson);
        Assert.Empty(simulation.Calls);
        Assert.Empty(state.RoleOverrides);
    }

    [Fact]
    public async Task RoleOverride_BaselineRebuildThrows_SavesEditWithNullBaseline()
    {
        var page = new FakeCutLabPageService();
        var simulation = new CutLabRoleEditServiceTests.CountingSimulationService { Failure = new InvalidOperationException() };
        var editor = new CutLabRoleEditService(simulation, Microsoft.Extensions.Logging.Abstractions.NullLogger<CutLabRoleEditService>.Instance);
        var controller = CreateController(page, roleEditService: editor);
        var request = new CutLabRequest { CutLabStateJson = CutLabStateSerializer.Serialize(CreateState()) };
        var response = await controller.RoleOverride(request, "Arcane Signet", "draw", CutLabRoleOverrideOperation.Add);
        var state = CutLabStateSerializer.Deserialize(page.LastRequest!.CutLabStateJson);
        Assert.Equal(4000, Assert.Single(simulation.Calls).Trials);
        Assert.Equal(["draw"], Assert.Single(state.RoleOverrides).Added);
        Assert.Null(state.BaselineSnapshot);
        Assert.Null(Assert.IsType<CutLabViewModel>(Assert.IsType<ViewResult>(response).Model).ErrorMessage);
    }

    private sealed class FakeCutLabPageService : ICutLabPageService
    {
        public int CallCount { get; private set; }

        public CutLabRequest? LastRequest { get; private set; }

        public CutLabProcessResult Result { get; set; } = new();

        public Task<CutLabProcessResult> ProcessAsync(CutLabRequest request, CancellationToken cancellationToken = default)
        {
            CallCount++;
            LastRequest = request;
            return Task.FromResult(Result);
        }
    }

    private sealed class ThrowingCutLabPageService(Exception exception) : ICutLabPageService
    {
        public Task<CutLabProcessResult> ProcessAsync(CutLabRequest request, CancellationToken cancellationToken = default)
            => Task.FromException<CutLabProcessResult>(exception);
    }

    private sealed class StateAwareCutLabPageService : ICutLabPageService
    {
        public CutLabRequest? LastRequest { get; private set; }

        public Task<CutLabProcessResult> ProcessAsync(CutLabRequest request, CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            if (string.IsNullOrWhiteSpace(request.DeckText))
            {
                return Task.FromResult(new CutLabProcessResult());
            }

            CutLabState state = CutLabStateSerializer.Deserialize(request.CutLabStateJson);
            state = state with
            {
                Intent = state.Intent with
                {
                    PlanProfile = new CutLabPlanProfile
                    {
                        Archetype = request.PlanArchetype,
                        GenericStrategies = request.PlanStrategies,
                        CommanderThemes = request.PlanThemes.Select(slug => new CutLabCommanderTheme { Slug = slug, DisplayName = slug }).ToArray(),
                    },
                },
            };
            return Task.FromResult(new CutLabProcessResult
            {
                State = state,
                SerializedStateJson = CutLabStateSerializer.Serialize(state),
                AvailableCommanderThemes = state.Intent.PlanProfile.CommanderThemes,
                CardCount = 100,
                HasResult = true,
                IsLegal = true,
                Findings = new CutLabStructuralFindingsResult([], true, true),
                RoundPlan = new CutLabRoundPlan
                {
                    Queue = [],
                    CardsRemainingToTarget = 0,
                },
            });
        }
    }

    private sealed class GoalStateAwareCutLabPageService : ICutLabPageService
    {
        public CutLabRequest? LastRequest { get; private set; }

        public Task<CutLabProcessResult> ProcessAsync(CutLabRequest request, CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            CutLabState state = CutLabStateSerializer.Deserialize(request.CutLabStateJson);
            return Task.FromResult(new CutLabProcessResult
            {
                State = state,
                SerializedStateJson = request.CutLabStateJson,
                CardCount = 100,
                HasResult = true,
                IsLegal = true,
                Findings = new CutLabStructuralFindingsResult([], true, true),
                CurrentSnapshot = BuildGoalSnapshot(state.Goals, 64, 71, 58),
            });
        }
    }

    private sealed class WhatifStateAwareCutLabPageService : ICutLabPageService
    {
        public CutLabRequest? LastRequest { get; private set; }

        public Task<CutLabProcessResult> ProcessAsync(CutLabRequest request, CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            CutLabState state = CutLabStateSerializer.Deserialize(request.CutLabStateJson) with
            {
                BaselineSnapshot = BuildGoalSnapshot(new CutLabGoalSettings(), 57, 68, 52),
            };
            return Task.FromResult(new CutLabProcessResult
            {
                State = state,
                SerializedStateJson = request.CutLabStateJson,
                CardCount = 100,
                HasResult = true,
                IsLegal = true,
                Findings = new CutLabStructuralFindingsResult([], true, true),
                CurrentSnapshot = BuildGoalSnapshot(state.Goals, 64, 71, 58),
            });
        }
    }

    private sealed class AdjustmentStateAwareCutLabPageService : ICutLabPageService
    {
        public CutLabRequest? LastRequest { get; private set; }

        public Task<CutLabProcessResult> ProcessAsync(CutLabRequest request, CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            CutLabState state = CutLabStateSerializer.Deserialize(request.CutLabStateJson);
            IReadOnlyList<CutLabPoolCard> workingList = CutLabWorkingList.Derive(state.Pool, state.Decisions, state.QuantityAdjustments);
            return Task.FromResult(new CutLabProcessResult
            {
                State = state,
                SerializedStateJson = request.CutLabStateJson,
                CardCount = workingList.Sum(card => card.Quantity),
                HasResult = true,
                IsLegal = true,
                Findings = new CutLabStructuralFindingsResult([], true, true),
                CurrentSnapshot = BuildGoalSnapshot(state.Goals, 64, 71, 58),
            });
        }
    }

    private sealed class FakeExportService : ICutLabExportService
    {
        public CutLabExportView View { get; set; } = new();

        public CutLabState? LastState { get; private set; }

        public string? LastPlayExperience { get; private set; }

        public IReadOnlyList<string>? LastCommanderNames { get; private set; }

        public Task<CutLabExportView> BuildExportAsync(CutLabState state, string playExperience, IReadOnlyList<string> commanderNames, CancellationToken cancellationToken)
        {
            LastState = state;
            LastPlayExperience = playExperience;
            LastCommanderNames = commanderNames;
            return Task.FromResult(View);
        }
    }

    private static CutLabState CreateState(params CutLabDecision[] decisions)
        => new()
        {
            Commander = "Zur the Enchanter",
            Pool =
            [
                new CutLabPoolCard
                {
                    Name = "Zur the Enchanter",
                    Quantity = 1,
                    TypeLine = "Legendary Creature",
                    IsCommander = true,
                    IsLocked = true,
                },
                new CutLabPoolCard
                {
                    Name = "Arcane Signet",
                    Quantity = 1,
                    TypeLine = "Artifact",
                },
                new CutLabPoolCard
                {
                    Name = "Counterspell",
                    Quantity = 99,
                    TypeLine = "Instant",
                },
            ],
            Decisions = decisions,
            OriginalEntries =
            [
                new CutLabOriginalEntry
                {
                    Name = "Zur the Enchanter",
                    Quantity = 1,
                    Board = "commander",
                },
                new CutLabOriginalEntry
                {
                    Name = "Arcane Signet",
                    Quantity = 1,
                    Board = "mainboard",
                },
                new CutLabOriginalEntry
                {
                    Name = "Counterspell",
                    Quantity = 99,
                    Board = "mainboard",
                },
            ],
            BaselineSnapshot = BuildGoalSnapshot(new CutLabGoalSettings(), 57, 68, 52),
            Intent = new CutLabIntent
            {
                PrimaryPlan = "Value enchantments",
                PlayExperience = "Focused",
                Bracket = 3,
            },
        };

    private static CutLabState CreateAdjustmentState()
        => new()
        {
            Commander = "Zur the Enchanter",
            Pool =
            [
                new CutLabPoolCard
                {
                    Name = "Zur the Enchanter",
                    Quantity = 1,
                    TypeLine = "Legendary Creature",
                    IsCommander = true,
                    IsLocked = true,
                },
                new CutLabPoolCard
                {
                    Name = "Counterspell",
                    Quantity = 97,
                    TypeLine = "Instant",
                },
            ],
            OriginalEntries =
            [
                new CutLabOriginalEntry
                {
                    Name = "Zur the Enchanter",
                    Quantity = 1,
                    Board = "commander",
                },
                new CutLabOriginalEntry
                {
                    Name = "Counterspell",
                    Quantity = 97,
                    Board = "mainboard",
                },
            ],
            BaselineSnapshot = BuildGoalSnapshot(new CutLabGoalSettings(), 57, 68, 52),
            Intent = new CutLabIntent
            {
                PrimaryPlan = "Value enchantments",
                PlayExperience = "Focused",
                Bracket = 3,
            },
        };

    private static CutLabMetricSnapshot BuildGoalSnapshot(CutLabGoalSettings goals, double commander, double engine, double representativeLine)
        => new()
        {
            Metrics =
            [
                new CutLabMetricValue
                {
                    Kind = CutLabMetricKind.CommanderByTurn,
                    Family = CutLabMetricFamily.CategoryByTurn,
                    Label = $"Commander by turn {goals.CommanderByTurn}",
                    Value = commander,
                    Unit = CutLabMetricUnit.Percent,
                },
                new CutLabMetricValue
                {
                    Kind = CutLabMetricKind.EngineByTurn,
                    Family = CutLabMetricFamily.CategoryByTurn,
                    Label = $"Engine by turn {goals.EngineByTurn}",
                    Value = engine,
                    Unit = CutLabMetricUnit.Percent,
                },
                new CutLabMetricValue
                {
                    Kind = CutLabMetricKind.RepresentativeLineByTurn,
                    Family = CutLabMetricFamily.CategoryByTurn,
                    Label = $"Representative line by turn {goals.RepresentativeLineByTurn}",
                    Value = representativeLine,
                    Unit = CutLabMetricUnit.Percent,
                },
            ],
        };

    private static CutLabMetricSnapshot BuildWhatifSnapshot(
        IReadOnlyList<DeckCardEntry> deckEntries,
        string? playExperience,
        int? trialsOverride,
        CutLabGoalSettings? goals,
        IReadOnlyList<CutLabRoleOverride>? roleOverrides)
    {
        double commander = deckEntries.Any(entry => entry.Card.Name == "Arcane Signet") ? 3 : 7;
        int goalTurn = goals?.CommanderByTurn ?? 3;
        return new CutLabMetricSnapshot
        {
            Metrics =
            [
                new CutLabMetricValue
                {
                    Kind = CutLabMetricKind.CommanderByTurn,
                    Family = CutLabMetricFamily.CategoryByTurn,
                    Label = $"Commander by turn {goalTurn}",
                    Value = commander,
                    Unit = CutLabMetricUnit.Percent,
                },
            ],
        };
    }

    private sealed class FakeAnalysisContextBuilder : ICutLabAnalysisContextBuilder
    {
        private readonly Dictionary<string, IReadOnlyList<ScryfallCardData>> _cachedCards = new(StringComparer.Ordinal);

        public Task<CutLabAnalysisContext> BuildAsync(
            IReadOnlyList<CutLabPoolCard> workingList,
            string playExperience,
            IReadOnlyList<string> commanderNames,
            IReadOnlyList<ScryfallCardData>? preResolvedCards = null,
            string? poolKey = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public bool TryGetCachedResolvedCards(IReadOnlyList<CutLabPoolCard> workingList, out IReadOnlyList<ScryfallCardData>? cards)
            => _cachedCards.TryGetValue(CutLabResolvedCardCache.ComputePoolKey(workingList), out cards);

        public Task<CutLabPoolResolution> ResolvePoolCardsAsync(
            IReadOnlyList<CutLabPoolCard> workingList,
            IReadOnlyList<ScryfallCardData>? preResolvedCards = null,
            string? poolKey = null,
            bool failOpenOnLookupErrors = true,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new CutLabPoolResolution(
                _cachedCards.TryGetValue(CutLabResolvedCardCache.ComputePoolKey(workingList), out IReadOnlyList<ScryfallCardData>? cards)
                    ? cards
                    : Array.Empty<ScryfallCardData>(),
                new Dictionary<string, string>()));

        public void PrimeResolvedCardsCache(
            IReadOnlyList<CutLabPoolCard> workingList,
            IReadOnlyList<ScryfallCardData> resolvedCards,
            IReadOnlyCollection<string>? unresolvedCardNames = null)
        {
            _cachedCards[CutLabResolvedCardCache.ComputePoolKey(workingList)] = resolvedCards;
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

        public void SeedFullPool(IReadOnlyList<CutLabPoolCard> pool)
        {
            _cachedCards[CutLabResolvedCardCache.ComputePoolKey(pool)] = pool
                .Select(card => new ScryfallCardData
                {
                    Name = card.Name,
                    TypeLine = card.TypeLine,
                })
                .ToArray();
        }
    }

    private sealed class ThrowingResolver : IScryfallCardResolver
    {
        public int ResolveSingleCalls { get; private set; }

        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted = null)
            => Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request));

        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => Task.FromResult<ScryfallCard?>(null);

        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => Task.FromResult<ScryfallCard?>(null);

        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken = default)
        {
            ResolveSingleCalls++;
            throw new InvalidOperationException("ResolveSingleAsync should not run for what-if preview.");
        }
    }
}
