using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Tests.Agent.Fixtures;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    /// <summary>Finishes a Trim revision using the package proof pinned by preview and apply.</summary>
    [Fact]
    public async Task PackageEvidence_TrimAppliedPreview_FinishesWithoutObserving()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests);
        await run.InitAsync();

        var preview = await PreviewPackageStatusAsync(run, Change(run.InitialId, removes: [Card(Cut)]), "Verified");
        AssertPackageGatePassed(preview);
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, Text(preview, "previewId")), "apply");

        var report = AssertOk(await run.InvokeAsync("", "finish", run.RunId), "finish").GetProperty("data");
        Assert.True(report.GetProperty("ruleValid").GetBoolean());
        Assert.Equal(preview.GetProperty("revisionId").GetGuid(), report.GetProperty("selectedRevisionId").GetGuid());
        AssertPackageObservationCount(run, requests, 0, 1);
    }

    /// <summary>Resolves an authorized Tune addition missing from the initial catalog before verifying and applying.</summary>
    [Fact]
    public async Task PackageEvidence_TuneUncatalogedAddition_VerifiesAndApplies()
    {
        var extra = Guid.NewGuid();
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests, extraCard: extra,
            goalEvidenceProducer: new AgentGoalEvidenceProducerFixture(),
            configureSpec: spec => spec with
            {
                Mode = AgentMode.Tune,
                Goals = [AgentAnalyzeWorkflowFixture.RoleGoal()],
                PoolMode = AgentPoolMode.AllLegal,
                ApproveAllLegal = true,
                InitialDeck = spec.InitialDeck.Where(card => card.CardId != extra)
                    .Select(card => card.CardId == Land ? Card(Land, 96) : card).ToArray(),
                CanonicalCards = spec.CanonicalCards.Where(card => card.Key != extra).ToDictionary(card => card.Key, card => card.Value),
                Providers = spec.Providers.Select(permission => permission.Provider == AgentProvider.Scryfall
                    ? permission with { AllowedData = [AgentProviderData.CardId, AgentProviderData.CardName] }
                    : permission).ToArray(),
            });
        await run.InitAsync();
        Assert.DoesNotContain(extra, AgentCommandSession.ReadCatalog(run.Store, run.State).Names.Keys);

        var preview = await PreviewPackageStatusAsync(run, Change(run.InitialId, adds: [Card(extra)], removes: [Card(Cut)]), "Verified");
        AssertPackageGatePassed(preview);
        Assert.Contains(extra, AgentCommandSession.ReadCatalog(run.Store, run.State).Names.Keys);
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, Text(preview, "previewId")), "apply");
        Assert.Equal(preview.GetProperty("revisionId").GetGuid(), run.State.CurrentRevisionId);
        Assert.Equal(1, SpellbookRequestCount(requests));
        // Why: A first preview with a measured goal charges the goal measurement and then the package check.
        Assert.Equal(2, run.State.GetChargedCost().Observations);
    }

    /// <summary>Completes a constraint-only Tune package when Spellbook verifies it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PackageEvidence_TuneCompletesConstraintOnlyPackage_RequiresWitness(bool listed)
    {
        var ring = Guid.NewGuid();
        var key = Guid.NewGuid();
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(ring, key, requests,
            configureSpec: spec => spec with
            {
                Mode = AgentMode.Tune,
                Goals = [],
                PoolMode = AgentPoolMode.AllLegal,
                ApproveAllLegal = true,
                InitialDeck = spec.InitialDeck.Where(card => card.CardId != key).ToArray()
            },
            spellbookResponse: listed ? null : () => Response(AgentComboInventoryTests.ProofResponse([])));
        await run.InitAsync();
        Assert.Equal(run.InitialId, run.State.CurrentRevisionId);

        var input = Change(run.InitialId, adds: [Card(key)], removes: [Card(Cut)]);
        var preview = await PreviewPackageStatusAsync(run, input, listed ? "Verified" : "NotListed");
        var previewId = Text(preview, "previewId");
        var evaluation = preview.GetProperty("data").GetProperty("evaluation");
        if (!listed)
        {
            Assert.Equal(nameof(AgentEvaluationDecision.ExplorationOnly), Text(evaluation, "decision"));
            AssertError(await run.InvokeAsync("", "apply", run.RunId, previewId),
                "apply", nameof(AgentErrorCode.RevisionEvidenceMissing), AgentCommandExitCodes.Rejected);
            Assert.Equal(run.InitialId, run.State.CurrentRevisionId);
            return;
        }

        AssertPackageGatePassed(preview);
        Assert.Equal(nameof(AgentEvaluationDecision.Accepted), Text(evaluation, "decision"));
        Assert.Contains("Required package 'ring-and-key'", Text(evaluation, "reason"));
        var charges = run.State.GetChargedCost();
        var replay = await PreviewPackageStatusAsync(run, input, "Verified");
        Assert.Equal(previewId, Text(replay, "previewId"));
        Assert.Equal(charges, run.State.GetChargedCost());
        Assert.Equal(1, SpellbookRequestCount(requests));
        Assert.Equal(nameof(AgentEvaluationDecision.Accepted), Text(replay.GetProperty("data").GetProperty("evaluation"), "decision"));

        AssertOk(await run.InvokeAsync("", "apply", run.RunId, previewId), "apply");
        Assert.NotEqual(run.InitialId, run.State.CurrentRevisionId);
        Assert.Equal(preview.GetProperty("revisionId").GetGuid(), run.State.CurrentRevisionId);
    }

    /// <summary>Declines an otherwise successful witness when submission omits an unrelated main-deck entry.</summary>
    [Fact]
    public async Task PackageEvidence_InexactCoverage_BlocksApplyAndRetries()
    {
        var extra = Guid.NewGuid();
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests, extraCard: extra,
            configureSpec: spec => spec with
            {
                InitialDeck = spec.InitialDeck.Select(card => card.CardId == Land ? Card(Land, 96) : card).ToArray(),
            },
            // Spellbook omits main-deck entries that resolve to the commander's canonical name.
            spellbookNames: new AgentComboInventoryTests.FixtureCanonicalNames(new Dictionary<string, string>
            {
                ["Fixture Extra"] = "Fixture Commander",
            }));
        await run.InitAsync();
        var input = Change(run.InitialId, removes: [Card(Cut)]);

        var preview = await PreviewPackageStatusAsync(run, input, "Incomplete", "CoverageNotExact");
        Assert.Equal("EntryNotSent", Text(preview.GetProperty("data").GetProperty("packageVerification"), "coverageReason"));
        Assert.Null(Require(run.Store.ReadRevisionPreview(run.RunId, Text(preview, "previewId"))).Candidate.PackageEvidence);
        AssertPackageObservationCount(run, requests, 0, 1);

        var apply = await run.InvokeAsync("", "apply", run.RunId, Text(preview, "previewId"));
        Assert.Equal(AgentCommandExitCodes.Rejected, apply.Code);
        AssertEnvelope(apply.Json, "apply", false);
        Assert.Equal(run.InitialId, run.State.CurrentRevisionId);

        var replay = await PreviewPackageStatusAsync(run, input, "Incomplete", "CoverageNotExact");
        Assert.Equal("EntryNotSent", Text(replay.GetProperty("data").GetProperty("packageVerification"), "coverageReason"));
        Assert.Null(Require(run.Store.ReadRevisionPreview(run.RunId, Text(replay, "previewId"))).Candidate.PackageEvidence);
        AssertPackageObservationCount(run, requests, 0, 2);
    }

    /// <summary>A run bound to a different observation context refuses the candidate check without a request or charge.</summary>
    [Fact]
    public async Task PackageEvidence_ObservationSourceMismatch_ReportsRefusalWithoutCharging()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests);
        await run.InitAsync();
        var state = run.State;
        var payload = JsonSerializer.SerializeToElement(state with
        {
            ObservationSource = new()
            {
                Source = state.RunSpec.Authorization.KnowledgeSource,
                ContextHash = new string('a', 64)
            }
        }, AgentRunStore.JsonOptions);
        var hash = AgentHash.Sha256(AgentRunStore.Canonicalize(payload));
        var statePath = Assert.Single(Directory.GetFiles(run.Root, "state.json", SearchOption.AllDirectories));
        File.WriteAllText(statePath, JsonSerializer.Serialize(new { sha256 = hash, payload }));

        var preview = await PreviewPackageStatusAsync(run, Change(run.InitialId, removes: [Card(Cut)]),
            "NotAttempted", "ObservationRefused");
        var verification = preview.GetProperty("data").GetProperty("packageVerification");
        Assert.Equal(nameof(AgentErrorCode.ObservationSourceMismatch), Text(verification, "diagnostic"));
        Assert.Equal(0, SpellbookRequestCount(requests));
        Assert.Equal(0, run.State.GetChargedCost().Observations);
    }

    /// <summary>Reports refusal when another reservation consumes the last Observation after planning.</summary>
    [Fact]
    public async Task PackageEvidence_ObservationBudgetSpentAfterPlan_ReportsRefusal()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests, observations: 1);
        await run.InitAsync();
        run.ConfigureObservationStore = store => Require(store.Reserve(run.RunId, AgentOperation.Observe));

        var preview = await PreviewPackageStatusAsync(run, Change(run.InitialId, removes: [Card(Cut)]),
            "NotAttempted", "ObservationRefused");
        var verification = preview.GetProperty("data").GetProperty("packageVerification");
        Assert.Equal(nameof(AgentErrorCode.BudgetExhausted), Text(verification, "diagnostic"));
        Assert.Equal(0, SpellbookRequestCount(requests));
        Assert.Equal(1, run.State.GetChargedCost().Observations);
    }

    /// <summary>Reports a charged observation whose result could not be committed.</summary>
    [Fact]
    public async Task PackageEvidence_ObservationCommitFails_ReportsUnrecordedCharge()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests);
        await run.InitAsync();
        var observationsBefore = run.State.GetChargedCost().Observations;
        AgentRunStore? observationStore = null;
        run.ConfigureObservationStore = store =>
        {
            observationStore = store;
            store.BeforeObservationWrite = () => throw new IOException("Injected observation write failure.");
        };

        try
        {
            var preview = await PreviewPackageStatusAsync(run, Change(run.InitialId, removes: [Card(Cut)]),
                "Failed", "ObservationNotRecorded");
            var verification = preview.GetProperty("data").GetProperty("packageVerification");
            Assert.Equal(nameof(AgentErrorCode.RunStorageFailure), Text(verification, "diagnostic"));
            Assert.Equal(1, SpellbookRequestCount(requests));
            Assert.Equal(observationsBefore + 1, run.State.GetChargedCost().Observations);
        }
        finally
        {
            if (observationStore is not null)
            {
                observationStore.BeforeObservationWrite = null;
            }
        }
    }

    /// <summary>Records and charges a candidate observation interrupted by the nested request cap or sealed deadline.</summary>
    [Fact]
    public async Task PackageEvidence_InterruptedObservation_ReportsFailureAndCharges()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests, candidateRequestCap: 1);
        await run.InitAsync();

        await PreviewPackageStatusAsync(run, Change(run.InitialId, removes: [Card(Cut)]), "Failed", "NestedRequestLimit");
        Assert.Equal(0, SpellbookRequestCount(requests));
        Assert.Equal(1, run.State.GetChargedCost().Observations);
    }

    [Fact]
    public async Task PackageEvidence_ObservationDeadline_RejectsPreviewAndCharges()
    {
        var requests = new ConcurrentQueue<Uri>();
        Action expire = () => throw new InvalidOperationException("The fixture has not started.");
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests,
            spellbookResponse: () =>
            {
                expire();
                return Response(PackageWitnessResponse());
            });
        await run.InitAsync();
        var sealedDeadline = run.State.RunSpec.Authorization.Budget.Deadline;
        expire = () => run.Clock.Now = sealedDeadline;

        var preview = await run.InvokeAsync(Change(run.InitialId, removes: [Card(Cut)]), "preview", run.RunId);
        AssertError(preview, "preview", nameof(AgentErrorCode.DeadlineExpired), AgentCommandExitCodes.Exhausted);
        if (preview.Json.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
        {
            Assert.False(data.TryGetProperty("packageVerification", out _));
        }

        Assert.Equal(1, SpellbookRequestCount(requests));
        Assert.Equal(1, run.State.GetChargedCost().Observations);
        var previewId = Assert.Single(run.State.RevisionPreviews).Key;
        Assert.Null(Require(run.Store.ReadRevisionPreview(run.RunId, previewId)).Candidate.PackageEvidence);
    }

    /// <summary>Rejects replay once the sealed deadline has passed and omits package verification from the error.</summary>
    [Fact]
    public async Task PackageEvidence_ExpiredReplay_OmitsPackageVerification()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests);
        await run.InitAsync();
        var input = Change(run.InitialId, removes: [Card(Cut)]);
        await PreviewPackageStatusAsync(run, input, "Verified");
        AssertPackageObservationCount(run, requests, 0, 1);

        run.Clock.Now = run.State.RunSpec.Authorization.Budget.Deadline;
        var replay = await run.InvokeAsync(input, "preview", run.RunId);
        AssertError(replay, "preview", nameof(AgentErrorCode.DeadlineExpired), AgentCommandExitCodes.Exhausted);
        if (replay.Json.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
        {
            Assert.False(data.TryGetProperty("packageVerification", out _));
        }

        AssertPackageObservationCount(run, requests, 0, 1);
    }

    /// <summary>Reopens a run and reports its recorded provider failure when the observation budget is spent.</summary>
    [Fact]
    public async Task PackageEvidence_FailedObservation_PersistsAcrossReopen()
    {
        var ring = Guid.NewGuid();
        var key = Guid.NewGuid();
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(ring, key, requests, observations: 1,
            spellbookResponse: () => Response("{}", HttpStatusCode.BadRequest));
        await run.InitAsync();
        var input = Change(run.InitialId, removes: [Card(Cut)]);
        var first = await PreviewPackageStatusAsync(run, input, "Failed", "ProviderFailure");
        AssertPackageObservationCount(run, requests, 0, 1);

        using var reopened = CreatePackageEvidenceFixture(ring, key, requests, reopen: run);
        var replay = await PreviewPackageStatusAsync(reopened, input, "Failed", "ProviderFailure");
        Assert.Equal(Text(first, "previewId"), Text(replay, "previewId"));
        AssertPackageObservationCount(reopened, requests, 0, 1);
    }

    /// <summary>Attaches a committed observation after reopening with no observations left and passes the apply gate.</summary>
    [Fact]
    public async Task PackageEvidence_ObservationCommittedBeforeExit_ReplayAttachesWithoutCharging()
    {
        var ring = Guid.NewGuid();
        var key = Guid.NewGuid();
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(ring, key, requests, observations: 1);
        await run.InitAsync();
        var preview = StoreUnobservedPackagePreview(run);
        var store = run.Store;
        var catalog = AgentCommandSession.ReadCatalog(store, run.State);
        var (result, reserved) = await run.Observe(store, run.RunId, run.Root)
            .ObservePreviewPackageAsync(AgentKnowledgeSource.Local, preview, catalog, CancellationToken.None);
        Assert.True(reserved);
        var evidence = Require(result);
        AssertPackageObservationCount(run, requests, 0, 1);
        Assert.Null(Require(store.ReadRevisionPreview(run.RunId, preview.Id)).Candidate.PackageEvidence);

        using var reopened = CreatePackageEvidenceFixture(ring, key, requests, reopen: run);
        var replay = await PreviewPackageStatusAsync(reopened, Change(run.InitialId, removes: [Card(Cut)]), "Verified");
        Assert.Equal(preview.Id, Text(replay, "previewId"));
        AssertPackageGatePassed(replay);
        var attached = Require(reopened.Store.ReadRevisionPreview(reopened.RunId, preview.Id)).Candidate.PackageEvidence;
        Assert.Equal(evidence.EvidenceId, Assert.IsType<AgentEvidence<AgentComboInventory>>(attached).EvidenceId);
        AssertOk(await reopened.InvokeAsync("", "apply", reopened.RunId, preview.Id), "apply");
        AssertPackageObservationCount(reopened, requests, 0, 1);
    }

    /// <summary>Refuses a stored preview whose unverified base stopped being current before its first package check.</summary>
    [Fact]
    public async Task PackageEvidence_StaleBase_DoesNotObserve()
    {
        var extra = Guid.NewGuid();
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests, extraCard: extra,
            configureSpec: spec => spec with
            {
                InitialDeck = spec.InitialDeck.Select(card => card.CardId == Land ? Card(Land, 96) : card).ToArray(),
            });
        await run.InitAsync();
        var stale = StoreUnobservedPackagePreview(run);
        var advancing = await PreviewPackageStatusAsync(run, Change(run.InitialId, removes: [Card(extra)]), "Verified");
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, Text(advancing, "previewId")), "apply");
        AssertPackageObservationCount(run, requests, 0, 1);

        var replay = await PreviewPackageStatusAsync(run, Change(run.InitialId, removes: [Card(Cut)]),
            "NotAttempted", "BaseNotCurrent");
        Assert.Equal(stale.Id, Text(replay, "previewId"));
        Assert.Null(Require(run.Store.ReadRevisionPreview(run.RunId, stale.Id)).Candidate.PackageEvidence);
        AssertPackageObservationCount(run, requests, 0, 1);
    }

    /// <summary>Ignores a legacy candidate observation with no proof and makes one fresh observation.</summary>
    [Fact]
    public async Task PackageEvidence_LegacyObservation_ObservesAndPinsNewEvidence()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests);
        await run.InitAsync();
        var preview = StoreUnobservedPackagePreview(run);
        var candidate = preview.Candidate.Revision;
        var store = run.Store;
        var reservation = Require(store.Reserve(run.RunId, AgentOperation.Observe));
        var legacy = new AgentEvidence<AgentComboInventory>
        {
            SchemaVersion = AgentEvaluationEvidence.ObservationSchemaVersion,
            EvidenceId = reservation.ReservationId,
            Tool = "spellbook",
            Provider = AgentProvider.Spellbook,
            DeckRevisionId = candidate.RevisionId,
            DeckHash = candidate.DeckHash,
            IntentRevisionId = candidate.IntentRevisionId,
            Settings = run.State.RunSpec.ToolSettings,
            ObservedAt = run.Clock.Now,
            Status = AgentEvidenceStatus.Available,
            ComboInventory = new AgentComboInventory(),
        };
        Require(store.Complete(run.RunId, reservation.ReservationId, AgentReservationStatus.Succeeded, legacy,
            health: null, cacheKey: null));
        var stored = Assert.Single(ReadPackageObservationBlobs(run));
        Assert.Equal(legacy.EvidenceId, stored.GetProperty("evidenceId").GetGuid());
        Assert.True(!stored.GetProperty("comboInventory").TryGetProperty("proof", out var proof) || proof.ValueKind == JsonValueKind.Null);

        var replay = await PreviewPackageStatusAsync(run, Change(run.InitialId, removes: [Card(Cut)]), "Verified");
        Assert.Equal(preview.Id, Text(replay, "previewId"));
        AssertPackageGatePassed(replay);
        var attached = Require(store.ReadRevisionPreview(run.RunId, preview.Id)).Candidate.PackageEvidence;
        Assert.NotEqual(legacy.EvidenceId, Assert.IsType<AgentEvidence<AgentComboInventory>>(attached).EvidenceId);
        AssertPackageObservationCount(run, requests, 1, 1);
    }

    /// <summary>Reuses the same verified evaluation across process boundaries, including apply by preview ID.</summary>
    [Fact]
    public async Task PackageEvidence_VerifiedPreview_ReopensForApplyAndReplay()
    {
        var ring = Guid.NewGuid();
        var key = Guid.NewGuid();
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(ring, key, requests, observations: 1);
        await run.InitAsync();
        var input = Change(run.InitialId, removes: [Card(Cut)]);
        var first = await PreviewPackageStatusAsync(run, input, "Verified");
        var previewId = Text(first, "previewId");
        AssertPackageObservationCount(run, requests, 0, 1);

        using (var applyProcess = CreatePackageEvidenceFixture(ring, key, requests, reopen: run))
        {
            AssertOk(await applyProcess.InvokeAsync("", "apply", applyProcess.RunId, previewId), "apply");
            Assert.Equal(first.GetProperty("revisionId").GetGuid(), applyProcess.State.CurrentRevisionId);
            AssertPackageObservationCount(applyProcess, requests, 0, 1);
        }

        using var replayProcess = CreatePackageEvidenceFixture(ring, key, requests, reopen: run);
        var replay = await PreviewPackageStatusAsync(replayProcess, input, "Verified");
        Assert.Equal(previewId, Text(replay, "previewId"));
        Assert.Equal(first.GetProperty("data").GetProperty("evaluation").GetRawText(),
            replay.GetProperty("data").GetProperty("evaluation").GetRawText());
        AssertPackageObservationCount(replayProcess, requests, 0, 1);
    }

    /// <summary>Leaves Analyze previews unchanged after an explicit candidate observation.</summary>
    [Fact]
    public async Task PackageEvidence_AnalyzeExplicitObservation_ReplayDoesNotAttach()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests,
            configureSpec: spec => spec with
            {
                Mode = AgentMode.Analyze,
                ToolSettings = spec.ToolSettings with
                {
                    Parameters = new Dictionary<string, string>(spec.ToolSettings.Parameters)
                    {
                        [AgentRunSpecDraftService.AnalyzeMaxLineageDepth] = AgentRunSpecDraftService.DefaultLineageDepth,
                    },
                },
            });
        await run.InitAsync();
        var input = Change(run.InitialId, removes: [Card(Cut)]);
        var first = await PreviewPackageStatusAsync(run, input, "NotRequired");
        var previewId = Text(first, "previewId");
        var stored = Require(run.Store.ReadRevisionPreview(run.RunId, previewId));
        Assert.Null(stored.Candidate.PackageEvidence);
        AssertPackageObservationCount(run, requests, 0, 0);

        AssertOk(await run.InvokeAsync("", "observe", run.RunId, "spellbook", "--revision",
            first.GetProperty("revisionId").GetGuid().ToString("D")), "observe");
        Assert.Equal(1, SpellbookRequestCount(requests));

        var replay = await PreviewPackageStatusAsync(run, input, "NotRequired");
        Assert.Equal(previewId, Text(replay, "previewId"));
        var replayed = Require(run.Store.ReadRevisionPreview(run.RunId, previewId));
        Assert.Null(replayed.Candidate.PackageEvidence);
        Assert.Equal(JsonSerializer.Serialize(stored, AgentCommandJson.Output),
            JsonSerializer.Serialize(replayed, AgentCommandJson.Output));
        AssertPackageObservationCount(run, requests, 0, 1);
    }

    /// <summary>Preserves the finish report, rollback, and compare behavior after applying a preview with package proof.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PackageEvidence_PinnedAppliedPreview_OtherOperationsDoNotObserve(bool finish)
    {
        var extra = Guid.NewGuid();
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests, extraCard: extra,
            configureSpec: spec => spec with
            {
                InitialDeck = spec.InitialDeck.Select(card => card.CardId == Land ? Card(Land, 96) : card).ToArray(),
            });
        await run.InitAsync();
        var first = await PreviewPackageStatusAsync(run, Change(run.InitialId, removes: [Card(Cut)]), "Verified");
        var second = await PreviewPackageStatusAsync(run, Change(run.InitialId, removes: [Card(extra)]), "Verified");
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, Text(first, "previewId")), "apply");
        AssertPackageObservationCount(run, requests, 0, 2);
        var current = run.State.CurrentRevisionId;

        var compare = await run.InvokeAsync("", "compare", run.RunId);
        AssertError(compare, "compare", nameof(AgentErrorCode.AnalyzeOperationUnavailable), AgentCommandExitCodes.Rejected);
        Assert.Equal(AgentErrorCode.RevisionNotComparable,
            run.Workflow.Compare(run.RunId, Text(first, "previewId"), Text(second, "previewId")).Error);
        AssertPackageObservationCount(run, requests, 0, 2);

        if (finish)
        {
            var report = AssertOk(await run.InvokeAsync("", "finish", run.RunId), "finish").GetProperty("data");
            Assert.Equal(current, report.GetProperty("selectedRevisionId").GetGuid());
            Assert.True(report.GetProperty("ruleValid").GetBoolean());
            var after = Assert.Single(report.GetProperty("requiredPackages").GetProperty("after").EnumerateArray());
            Assert.Equal("ring-and-key", Text(after, "id"));
            var pinned = Require(run.Store.ReadRevisionPreview(run.RunId, Text(first, "previewId"))).Candidate.PackageEvidence;
            Assert.Equal(Assert.IsType<AgentEvidence<AgentComboInventory>>(pinned).EvidenceId,
                after.GetProperty("evidenceId").GetGuid());
        }
        else
        {
            var authorization = run.Authorization(run.State.RunId, run.InitialId);
            AssertOk(await run.InvokeAsync("", "rollback", run.RunId, current.ToString("D"), run.InitialId.ToString("D"),
                "--authorization", authorization), "rollback");
            Assert.Equal(run.InitialId, run.State.CurrentRevisionId);
        }

        AssertPackageObservationCount(run, requests, 0, 2);
    }

    /// <summary>Reobserves a declined incomplete answer inside the cache window without copying the original evidence.</summary>
    [Fact]
    public async Task PackageEvidence_DeclinedIncompleteObservation_ImmediateReplayDoesNotCopyEvidence()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests,
            spellbookResponse: () => Response("""{"next":"?page=2","results":{"included":[],"almostIncluded":[]}}"""));
        await run.InitAsync();
        var input = Change(run.InitialId, removes: [Card(Cut)]);
        var first = await PreviewPackageStatusAsync(run, input, "Incomplete", "ScanIncomplete");
        AssertPackageScanReason(first, "MoreResults");
        AssertPackageObservationCount(run, requests, 0, 1);
        var original = Assert.Single(ReadPackageObservationBlobs(run));

        var replay = await PreviewPackageStatusAsync(run, input, "Incomplete", "ScanIncomplete");
        AssertPackageScanReason(replay, "MoreResults");
        Assert.Equal(Text(first, "previewId"), Text(replay, "previewId"));
        AssertPackageObservationCount(run, requests, 0, 2);

        var observations = ReadPackageObservationBlobs(run);
        Assert.Equal(2, observations.Length);
        var evidenceId = original.GetProperty("evidenceId").GetGuid();
        var originalAfterReplay = Assert.Single(observations, evidence => evidence.GetProperty("evidenceId").GetGuid() == evidenceId);
        Assert.Equal(original.GetRawText(), originalAfterReplay.GetRawText());
        var latest = Assert.Single(observations, evidence => evidence.GetProperty("evidenceId").GetGuid() != evidenceId);
        Assert.True(!latest.TryGetProperty("reusedEvidenceId", out var reused) || reused.ValueKind == JsonValueKind.Null);
        Assert.Null(Require(run.Store.ReadRevisionPreview(run.RunId, Text(replay, "previewId"))).Candidate.PackageEvidence);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PackageEvidence_InitialTuneFinish_RequiresObservation(bool observed)
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests,
            configureSpec: spec => TunePackageSpec(spec, landCount: 96));
        await run.InitAsync();
        var evidenceId = observed ? await ObserveInitialPackageAsync(run) : (Guid?)null;

        var requestsBeforeFinish = requests.Count;
        var finish = await run.InvokeAsync("", "finish", run.RunId);
        Assert.Equal(requestsBeforeFinish, requests.Count);

        if (observed)
        {
            var report = AssertOk(finish, "finish").GetProperty("data");
            Assert.Equal(run.InitialId, report.GetProperty("selectedRevisionId").GetGuid());
            Assert.Equal(evidenceId, run.State.Finalization?.PackageEvidenceId);
            AssertPackageReportEvidence(report, "before", evidenceId);
            AssertPackageReportEvidence(report, "after", evidenceId);
        }
        else
        {
            AssertError(finish, "finish", nameof(AgentErrorCode.NoEligibleRevision), AgentCommandExitCodes.Rejected);
            Assert.Null(run.State.Finalization);
        }

        AssertPackageObservationCount(run, requests, 0, observed ? 1 : 0);
    }

    [Fact]
    public async Task PackageEvidence_ModelRollbackToFirstAppliedTuneDeck_UsesPinAfterReopen()
    {
        var ring = Guid.NewGuid();
        var key = Guid.NewGuid();
        var extra = Guid.NewGuid();
        var requests = new ConcurrentQueue<Uri>();
        var producer = new AgentGoalEvidenceProducerFixture
        {
            MeasureValue = revision => revision.Entries.Single(card => card.CardId == Land).Quantity,
        };
        using var run = CreatePackageEvidenceFixture(ring, key, requests, extraCard: extra, goalEvidenceProducer: producer,
            configureSpec: spec => TunePackageSpec(spec, landCount: 95) with
            {
                Goals = [AgentAnalyzeWorkflowFixture.RoleGoal() with { RegressionTolerance = 1 }],
            });
        await run.InitAsync();

        var first = await ApplyVerifiedPackageChangeAsync(run, run.InitialId, [Card(Land)], [Card(Cut)]);
        var firstId = first.Candidate.Revision.RevisionId;
        var pin = Assert.IsType<AgentEvidence<AgentComboInventory>>(first.Candidate.PackageEvidence);
        using var secondProcess = CreatePackageEvidenceFixture(ring, key, requests, extraCard: extra,
            goalEvidenceProducer: producer, reopen: run);
        var second = await ApplyVerifiedPackageChangeAsync(secondProcess, firstId, [Card(Land)], [Card(extra)]);
        var secondId = second.Candidate.Revision.RevisionId;
        Assert.Equal(96m, run.State.GoalMeasurements[firstId][0].Evidence!.Result!.Value);
        Assert.Equal(97m, run.State.GoalMeasurements[secondId][0].Evidence!.Result!.Value);
        AssertPackageObservationCount(run, requests, 2, 2);

        using var rollbackProcess = CreatePackageEvidenceFixture(ring, key, requests, extraCard: extra, reopen: run);
        var requestsBeforeRollback = requests.Count;
        var rollback = AssertOk(await RollbackPackageAsync(rollbackProcess, secondId, firstId), "rollback");
        Assert.Equal(requestsBeforeRollback, requests.Count);
        AssertPackageGatePassed(rollback);
        Assert.Equal(firstId, rollbackProcess.State.CurrentRevisionId);
        AssertPackageObservationCount(run, requests, 2, 2);

        using var finishProcess = CreatePackageEvidenceFixture(ring, key, requests, extraCard: extra, reopen: run);
        var requestsBeforeFinish = requests.Count;
        var report = AssertOk(await finishProcess.InvokeAsync("", "finish", run.RunId), "finish").GetProperty("data");
        Assert.Equal(requestsBeforeFinish, requests.Count);
        Assert.Equal(firstId, report.GetProperty("selectedRevisionId").GetGuid());
        Assert.Equal(pin.EvidenceId, finishProcess.State.Finalization?.PackageEvidenceId);
        AssertPackageReportEvidence(report, "after", pin.EvidenceId);
        AssertPackageObservationCount(run, requests, 2, 2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PackageEvidence_ModelRollbackToInitialTuneDeck_RequiresObservation(bool observed)
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests,
            goalEvidenceProducer: new AgentGoalEvidenceProducerFixture(),
            configureSpec: spec => TunePackageSpec(spec, landCount: 96) with
            {
                Goals = [AgentAnalyzeWorkflowFixture.RoleGoal() with { RegressionTolerance = 1 }],
            });
        await run.InitAsync();
        if (observed)
        {
            await ObserveInitialPackageAsync(run);
        }

        var applied = await ApplyVerifiedPackageChangeAsync(run, run.InitialId, [Card(Land)], [Card(Cut)]);
        var current = applied.Candidate.Revision.RevisionId;
        AssertPackageObservationCount(run, requests, 1, observed ? 2 : 1);

        var requestsBeforeRollback = requests.Count;
        var rollback = await RollbackPackageAsync(run, current, run.InitialId);
        Assert.Equal(requestsBeforeRollback, requests.Count);

        if (observed)
        {
            AssertPackageGatePassed(AssertOk(rollback, "rollback"));
            Assert.Equal(run.InitialId, run.State.CurrentRevisionId);
        }
        else
        {
            AssertError(rollback, "rollback", nameof(AgentErrorCode.RevisionEvidenceMissing), AgentCommandExitCodes.Rejected);
            Assert.Equal(current, run.State.CurrentRevisionId);
        }

        AssertPackageObservationCount(run, requests, 1, observed ? 2 : 1);
    }

    [Fact]
    public async Task PackageEvidence_TrimModelRollback_RefusesRestoringCutCardWithEvidence()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests);
        await run.InitAsync();
        await ObserveInitialPackageAsync(run);
        var applied = await ApplyVerifiedPackageChangeAsync(run, run.InitialId, [], [Card(Cut)]);
        var current = applied.Candidate.Revision.RevisionId;
        AssertPackageObservationCount(run, requests, 0, 2);

        var requestsBeforeRollback = requests.Count;
        var rollback = await RollbackPackageAsync(run, current, run.InitialId);
        Assert.Equal(requestsBeforeRollback, requests.Count);

        AssertError(rollback, "rollback", nameof(AgentErrorCode.RevisionRejected), AgentCommandExitCodes.Rejected);
        Assert.Contains("This pool permits only removals from the current revision.", rollback.Json.GetRawText());
        Assert.Equal(current, run.State.CurrentRevisionId);
        AssertPackageObservationCount(run, requests, 0, 2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PackageEvidence_AppliedTuneSwap_ReportUsesInitialObservationAndAppliedPin(bool observed)
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests,
            goalEvidenceProducer: new AgentGoalEvidenceProducerFixture(),
            configureSpec: spec => TunePackageSpec(spec, landCount: 96) with
            {
                Goals = [AgentAnalyzeWorkflowFixture.RoleGoal()],
            });
        await run.InitAsync();
        var initialEvidenceId = observed ? await ObserveInitialPackageAsync(run) : (Guid?)null;
        var applied = await ApplyVerifiedPackageChangeAsync(run, run.InitialId, [Card(Land)], [Card(Cut)]);
        var pin = Assert.IsType<AgentEvidence<AgentComboInventory>>(applied.Candidate.PackageEvidence);
        AssertPackageObservationCount(run, requests, 1, observed ? 2 : 1);

        var requestsBeforeFinish = requests.Count;
        var report = AssertOk(await run.InvokeAsync("", "finish", run.RunId), "finish").GetProperty("data");
        Assert.Equal(requestsBeforeFinish, requests.Count);

        Assert.Equal(applied.Candidate.Revision.RevisionId, report.GetProperty("selectedRevisionId").GetGuid());
        AssertPackageReportEvidence(report, "before", initialEvidenceId);
        AssertPackageReportEvidence(report, "after", pin.EvidenceId);
        AssertPackageObservationCount(run, requests, 1, observed ? 2 : 1);
    }

    [Fact]
    public async Task PackageEvidence_LegacyFinalization_ReportOmitsObservation()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests,
            configureSpec: spec => TunePackageSpec(spec, landCount: 96));
        await run.InitAsync();
        await ObserveInitialPackageAsync(run);
        var state = run.State;
        var initial = Require(run.Store.ReadRevision(run.RunId, run.InitialId));
        var observation = Assert.IsType<AgentEvidence<JsonElement>>(
            Assert.Single(ReadPackageObservationBlobs(run)).Deserialize<AgentEvidence<JsonElement>>(AgentRunStore.JsonOptions));
        var evidence = AgentPackageEvidence.FromObservation(observation, Assert.IsType<AgentComboInventory>(observation.ComboInventory));
        var evaluation = run.Workflow.AssessEligibility(state, initial, new AgentRevisionEvidence { Packages = evidence }).Evaluation;
        Assert.Equal(AgentEvaluationStoppingReason.AlreadySatisfied, evaluation.StoppingReason);
        var applied = run.Store.ReadAppliedPreview(run.RunId, run.InitialId);
        Assert.Null(applied.Error);
        Assert.Null(applied.Value);

        var statePath = Assert.Single(Directory.GetFiles(run.Root, "state.json", SearchOption.AllDirectories));
        var artifact = JsonSerializer.SerializeToElement(evaluation, AgentRunStore.JsonOptions);
        var bytes = AgentRunStore.Canonicalize(artifact);
        var hash = AgentHash.Sha256(bytes);
        File.WriteAllBytes(AgentRunStore.BlobPath(Path.GetDirectoryName(statePath)!, hash), bytes);
        WritePackageFixtureState(run, state with
        {
            Finalization = new AgentRunFinalization
            {
                SelectedRevisionId = run.InitialId,
                DeckHash = initial.DeckHash,
                FinalizedAt = run.Clock.Now,
            },
            BlobHashes = [.. state.BlobHashes, hash],
            Decisions = [.. state.Decisions, new AgentRunDecision
            {
                Operation = AgentOperation.Finish,
                RevisionId = run.InitialId,
                CurrentRevisionId = run.InitialId,
                RecordedAt = run.Clock.Now,
                Rationale = evaluation.Reason,
                EvidenceHashes = [hash],
            }],
        });

        var requestsBeforeFinish = requests.Count;
        var report = AssertOk(await run.InvokeAsync("", "finish", run.RunId), "finish").GetProperty("data");
        Assert.Equal(requestsBeforeFinish, requests.Count);

        Assert.Equal(run.InitialId, report.GetProperty("selectedRevisionId").GetGuid());
        AssertPackageReportEvidence(report, "before", null);
        AssertPackageReportEvidence(report, "after", null);
        AssertPackageObservationCount(run, requests, 0, 1);
    }

    [Fact]
    public async Task PackageEvidence_FailedBuildFinish_ReportsConflictWithNewerWitness()
    {
        var requests = new ConcurrentQueue<Uri>();
        var listed = false;
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests,
            configureSpec: spec => spec with
            {
                Mode = AgentMode.Build,
                PoolMode = AgentPoolMode.ApprovedList,
                ApprovedPool = spec.InitialDeck.Where(card => card.Zone == AgentZone.MainDeck).ToArray(),
                InitialDeck = spec.InitialDeck.Select(card => card.CardId == Land ? Card(Land, 95) : card).ToArray(),
            },
            spellbookResponse: () => Response(listed ? PackageWitnessResponse() : AgentComboInventoryTests.ProofResponse([])));
        await run.InitAsync();
        await ObserveInitialPackageAsync(run);

        // Why: Keep the stored negative observation and bypass its cache entry for the second request.
        WritePackageFixtureState(run, run.State with { ObservationCache = new Dictionary<string, string>() });
        run.Clock.Now = run.Clock.Now.AddSeconds(1);
        listed = true;
        AssertOk(await run.InvokeAsync("", "observe", run.RunId, "spellbook", "--revision", run.InitialId.ToString("D")),
            "observe");

        var observations = ReadPackageObservationBlobs(run)
            .Select(blob => Assert.IsType<AgentEvidence<JsonElement>>(blob.Deserialize<AgentEvidence<JsonElement>>(AgentRunStore.JsonOptions)))
            .OrderBy(observation => observation.ObservedAt).ToArray();
        Assert.Equal(2, observations.Length);
        Assert.True(observations[0].ObservedAt < observations[1].ObservedAt);
        Assert.Equal(AgentSpellbookPackageStatus.NotListed, StoredPackageStatus(observations[0]));
        Assert.Equal(AgentSpellbookPackageStatus.Witnessed, StoredPackageStatus(observations[1]));
        var applied = run.Store.ReadAppliedPreview(run.RunId, run.InitialId);
        Assert.Null(applied.Error);
        Assert.Null(applied.Value);
        AssertPackageObservationCount(run, requests, 0, 2);

        var requestsBeforeFinish = requests.Count;
        var finish = await run.InvokeAsync("", "finish", run.RunId);
        Assert.Equal(requestsBeforeFinish, requests.Count);

        AssertError(finish, "finish", nameof(AgentErrorCode.NoEligibleRevision), AgentCommandExitCodes.Rejected);
        var outcome = finish.Json.GetProperty("data").GetProperty("outcome");
        Assert.Equal("ring-and-key", Assert.Single(outcome.GetProperty("unverifiedRequiredPackageIds").EnumerateArray()).GetString());
        Assert.Null(run.State.Finalization);
        AssertPackageObservationCount(run, requests, 0, 2);
    }

    private static AgentSpellbookPackageStatus StoredPackageStatus(AgentEvidence<JsonElement> observation) =>
        Assert.Single(Assert.IsType<AgentSpellbookProof>(observation.ComboInventory?.Proof).PackageResults).Status;

    private static void WritePackageFixtureState(Fixture run, AgentRunState state)
    {
        var payload = JsonSerializer.SerializeToElement(state, AgentRunStore.JsonOptions);
        var hash = AgentHash.Sha256(AgentRunStore.Canonicalize(payload));
        var statePath = Assert.Single(Directory.GetFiles(run.Root, "state.json", SearchOption.AllDirectories));
        File.WriteAllText(statePath, JsonSerializer.Serialize(new { sha256 = hash, payload }));
    }

    private static AgentCommandRunSpec TunePackageSpec(AgentCommandRunSpec spec, int landCount) => spec with
    {
        Mode = AgentMode.Tune,
        PoolMode = AgentPoolMode.AllLegal,
        ApproveAllLegal = true,
        InitialDeck = spec.InitialDeck.Select(card => card.CardId == Land ? Card(Land, landCount) : card).ToArray(),
    };

    private static async Task<Guid> ObserveInitialPackageAsync(Fixture run)
    {
        AssertOk(await run.InvokeAsync("", "observe", run.RunId, "spellbook", "--revision", run.InitialId.ToString("D")),
            "observe");
        return Assert.Single(ReadPackageObservationBlobs(run)).GetProperty("evidenceId").GetGuid();
    }

    private static async Task<AgentRevisionPreview> ApplyVerifiedPackageChangeAsync(
        Fixture run, Guid baseline, AgentCardQuantity[] adds, AgentCardQuantity[] removes)
    {
        var preview = await PreviewPackageStatusAsync(run, Change(baseline, adds: adds, removes: removes), "Verified");
        AssertPackageGatePassed(preview);
        var previewId = Text(preview, "previewId");
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, previewId), "apply");
        var applied = Require(run.Store.ReadRevisionPreview(run.RunId, previewId));
        Assert.Equal(applied.Candidate.Revision.RevisionId, run.State.CurrentRevisionId);
        return applied;
    }

    private static Task<CommandResult> RollbackPackageAsync(Fixture run, Guid current, Guid target) =>
        run.InvokeAsync("", "rollback", run.RunId, current.ToString("D"), target.ToString("D"));

    private static void AssertPackageReportEvidence(JsonElement report, string side, Guid? evidenceId)
    {
        var package = Assert.Single(report.GetProperty("requiredPackages").GetProperty(side).EnumerateArray());
        Assert.Equal("ring-and-key", Text(package, "id"));
        if (evidenceId is { } id)
        {
            Assert.Equal(id, package.GetProperty("evidenceId").GetGuid());
        }
        else
        {
            Assert.Equal(JsonValueKind.Null, package.GetProperty("evidenceId").ValueKind);
        }
    }

    private static AgentRevisionPreview StoreUnobservedPackagePreview(Fixture run) =>
        Require(run.Workflow.Preview(run.RunId, new AgentRevisionChangeSet { BaseRevisionId = run.InitialId, Removes = [Card(Cut)] }));

    private static JsonElement[] ReadPackageObservationBlobs(Fixture run) =>
        run.State.BlobHashes.Select(hash => run.Store.ReadBlob(run.RunId, hash).Value)
            .Where(blob => blob.ValueKind == JsonValueKind.Object
                && blob.TryGetProperty("tool", out var tool) && tool.GetString() == "spellbook")
            .ToArray();
}
