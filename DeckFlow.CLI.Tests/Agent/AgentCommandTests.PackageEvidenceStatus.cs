using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    /// <summary>Verifies an intact package when a Tune swap adds a card.</summary>
    [Fact]
    public async Task PackageEvidence_TuneSwap_Verifies()
    {
        var extra = Guid.NewGuid();
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests, extraCard: extra,
            configureSpec: spec => spec with
            {
                Mode = AgentMode.Tune,
                PoolMode = AgentPoolMode.ApprovedList,
                ApprovedPool = spec.InitialDeck.ToArray(),
                InitialDeck = spec.InitialDeck.Where(card => card.CardId != extra)
                    .Select(card => card.CardId == Land ? Card(Land, 96) : card).ToArray(),
            });
        await run.InitAsync();
        var observations = run.State.GetChargedCost().Observations;

        await PreviewPackageStatusAsync(run, Change(run.InitialId, adds: [Card(extra)], removes: [Card(Cut)]), "Verified");
        AssertPackageObservationCount(run, requests, observations, 1);
    }

    /// <summary>Defers package verification for a draft and attaches observed evidence when Build reaches 100 cards.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PackageEvidence_BuildDraft_ObservesOnlyAtOneHundredCards(bool complete)
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests,
            configureSpec: spec => spec with
            {
                Mode = AgentMode.Build,
                PoolMode = AgentPoolMode.ApprovedList,
                ApprovedPool = spec.InitialDeck.ToArray(),
                InitialDeck = spec.InitialDeck.Select(card => card.CardId == Land ? Card(Land, 94) : card).ToArray(),
            });
        await run.InitAsync();
        var observations = run.State.GetChargedCost().Observations;

        var preview = await PreviewPackageStatusAsync(run, Change(run.InitialId, adds: [Card(Land, complete ? 2 : 1)]),
            complete ? "Verified" : "Deferred");
        AssertPackageObservationCount(run, requests, observations, complete ? 1 : 0);
        if (complete)
        {
            var stored = Require(run.Store.ReadRevisionPreview(run.RunId, Text(preview, "previewId")));
            Assert.NotNull(stored.Candidate.PackageEvidence);
            AssertPackageGatePassed(preview);
        }
    }

    /// <summary>Observes an intact package while a conform cut reduces inherited prohibited cards.</summary>
    [Fact]
    public async Task PackageEvidence_ConformCut_ObservesAndPassesPackageGate()
    {
        var extra = Guid.NewGuid();
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests, extraCard: extra,
            configureSpec: spec => spec with
            {
                Constraints = spec.Constraints with { ProhibitedCards = [Cut, extra] },
                InitialDeck = spec.InitialDeck.Select(card => card.CardId == Land ? Card(Land, 97) : card).ToArray(),
            });
        await run.InitAsync();
        var observations = run.State.GetChargedCost().Observations;

        var preview = await PreviewPackageStatusAsync(run, Change(run.InitialId, removes: [Card(Cut)]), "Verified");
        AssertPackageObservationCount(run, requests, observations, 1);
        var gates = preview.GetProperty("data").GetProperty("evaluation").GetProperty("gates").EnumerateArray().ToArray();
        Assert.DoesNotContain(gates, gate =>
            gate.TryGetProperty("validationReason", out var reason) && reason.GetString() == "RequiredPackage");
        Assert.Contains(gates, gate => Text(gate, "status") == "Diagnostic" && Text(gate, "validationReason") == "ProhibitedCard");
    }

    /// <summary>Reports required conditions as unsupported and blocks apply without observing.</summary>
    [Fact]
    public async Task PackageEvidence_RequiredConditions_BlocksApplyWithoutObserving()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests, requiredConditions: true);
        await run.InitAsync();
        var observations = run.State.GetChargedCost().Observations;

        var preview = await PreviewPackageStatusAsync(run, Change(run.InitialId, removes: [Card(Cut)]),
            "Unsupported", "RequiredConditionsPresent");
        AssertPackageObservationCount(run, requests, observations, 0);
        var apply = await run.InvokeAsync("", "apply", run.RunId, Text(preview, "previewId"));
        Assert.Equal(AgentCommandExitCodes.Rejected, apply.Code);
        AssertEnvelope(apply.Json, "apply", false);
        Assert.Equal(run.InitialId, run.State.CurrentRevisionId);
    }

    /// <summary>Reuses a complete negative answer on replay without a new request or charge.</summary>
    [Fact]
    public async Task PackageEvidence_NotListed_ReplayDoesNotObserve()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests,
            spellbookResponse: () => Response(AgentComboInventoryTests.ProofResponse([])));
        await run.InitAsync();
        var observations = run.State.GetChargedCost().Observations;
        var input = Change(run.InitialId, removes: [Card(Cut)]);

        var first = await PreviewPackageStatusAsync(run, input, "NotListed");
        AssertPackageObservationCount(run, requests, observations, 1);
        var replay = await PreviewPackageStatusAsync(run, input, "NotListed");
        Assert.Equal(Text(first, "previewId"), Text(replay, "previewId"));
        AssertPackageObservationCount(run, requests, observations, 1);
    }

    /// <summary>Reports missing pagination as incomplete and accepts a complete negative answer on replay.</summary>
    [Fact]
    public async Task PackageEvidence_MissingNext_ReplayReportsNotListed()
    {
        var requests = new ConcurrentQueue<Uri>();
        var response = """{"results":{"included":[],"almostIncluded":[]}}""";
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests,
            spellbookResponse: () => Response(response));
        await run.InitAsync();
        var observations = run.State.GetChargedCost().Observations;
        var input = Change(run.InitialId, removes: [Card(Cut)]);

        var first = await PreviewPackageStatusAsync(run, input, "Incomplete", "ScanIncomplete");
        AssertPackageScanReason(first, "PaginationUnknown");
        AssertPackageObservationCount(run, requests, observations, 1);

        response = AgentComboInventoryTests.ProofResponse([]);
        await PreviewPackageStatusAsync(run, input, "NotListed");
        AssertPackageObservationCount(run, requests, observations, 2);
    }

    /// <summary>Retries an incomplete scan and passes the package gate when replay finds a witness.</summary>
    [Fact]
    public async Task PackageEvidence_MoreResults_ReplayVerifies()
    {
        var requests = new ConcurrentQueue<Uri>();
        var response = """{"next":"?page=2","results":{"included":[],"almostIncluded":[]}}""";
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests,
            spellbookResponse: () => Response(response));
        await run.InitAsync();
        var observations = run.State.GetChargedCost().Observations;
        var input = Change(run.InitialId, removes: [Card(Cut)]);

        var first = await PreviewPackageStatusAsync(run, input, "Incomplete", "ScanIncomplete");
        AssertPackageScanReason(first, "MoreResults");
        AssertPackageObservationCount(run, requests, observations, 1);

        response = PackageWitnessResponse();
        var replay = await PreviewPackageStatusAsync(run, input, "Verified");
        AssertPackageGatePassed(replay);
        AssertPackageObservationCount(run, requests, observations, 2);
    }

    /// <summary>Retries provider failure on replay and charges two Observations and one Proposal in total.</summary>
    [Fact]
    public async Task PackageEvidence_ProviderFailure_ReplayRetries()
    {
        var requests = new ConcurrentQueue<Uri>();
        var fail = true;
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests,
            spellbookResponse: () => fail ? Response("{}", HttpStatusCode.BadRequest) : Response(PackageWitnessResponse()));
        await run.InitAsync();
        var input = Change(run.InitialId, removes: [Card(Cut)]);

        var first = await PreviewPackageStatusAsync(run, input, "Failed", "ProviderFailure");
        AssertPackageObservationCount(run, requests, 0, 1);
        Assert.Equal(1, run.State.GetChargedCost().Proposals);

        fail = false;
        var replay = await PreviewPackageStatusAsync(run, input, "Verified");
        Assert.Equal(Text(first, "previewId"), Text(replay, "previewId"));
        AssertPackageObservationCount(run, requests, 0, 2);
        Assert.Equal(1, run.State.GetChargedCost().Proposals);
    }

    /// <summary>Reports an exhausted Observation budget without sending a Spellbook request.</summary>
    [Fact]
    public async Task PackageEvidence_ObservationBudgetExhausted_DoesNotObserve()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests, observations: 1);
        await run.InitAsync();
        run.SpendObservation();

        await PreviewPackageStatusAsync(run, Change(run.InitialId, removes: [Card(Cut)]), "NotAttempted", "NoObservationBudget");
        AssertPackageObservationCount(run, requests, 1, 0);
    }

    /// <summary>Rejects duplicate or missing catalog names before reserving a package Observation.</summary>
    [Theory]
    [InlineData(true, "OtherGateFailed")]
    [InlineData(false, "CardNameMissing")]
    public async Task PackageEvidence_InvalidCatalogName_DoesNotReserveObservation(bool duplicate, string reason)
    {
        var extra = Guid.NewGuid();
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests, extraCard: extra,
            configureSpec: spec => spec with
            {
                InitialDeck = spec.InitialDeck.Select(card => card.CardId == Land ? Card(Land, 96) : card).ToArray(),
            });
        await run.InitAsync();

        // CLI initialization rejects these names. Seed a committed catalog to exercise the preview guard.
        var spec = run.State.RunSpec;
        var revision = Require(run.Store.ReadRevision(run.RunId, run.InitialId));
        var cards = run.Spec.CanonicalCards.Where(pair => duplicate || pair.Key != extra).ToDictionary(pair => pair.Key,
            pair => new AgentRunCatalogCard
            {
                Name = pair.Key == extra ? "Island" : pair.Value.Name,
                NameVerified = true,
            });
        var catalog = JsonSerializer.SerializeToElement(new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind, cards),
            AgentCommandJson.Stored);
        var id = Guid.NewGuid();
        var seededSpec = spec with { RunId = id, Authorization = spec.Authorization with { RunFamilyId = id } };
        var runId = id.ToString("D");
        Require(run.Store.Create(seededSpec, revision, [catalog]));

        var preview = await PreviewPackageStatusAsync(run, Change(run.InitialId, removes: [Card(Cut)]),
            "NotAttempted", reason, runId);
        if (duplicate)
        {
            var gates = preview.GetProperty("data").GetProperty("evaluation").GetProperty("gates");
            Assert.True(gates.EnumerateArray().Any(gate =>
                Text(gate, "status") == "Failed" && Text(gate, "validationReason") == "DuplicateCard"),
                $"Expected a failed DuplicateCard gate. Actual: {gates.GetRawText()}.");
        }

        Assert.Equal(0, SpellbookRequestCount(requests));
        var state = Require(run.Store.Open(runId));
        Assert.Equal(0, state.GetChargedCost().Observations);
        Assert.DoesNotContain(state.Reservations, reservation => reservation.Cost.Observations > 0);
    }

    /// <summary>Rejects caller-supplied package evidence before observing or storing a preview.</summary>
    [Fact]
    public async Task PackageEvidence_InputEvidence_IsRejectedBeforeObservationOrStorage()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests);
        await run.InitAsync();
        var observations = run.State.GetChargedCost().Observations;

        var input = Change(run.InitialId, removes: [Card(Cut)]);
        var suppliedEvidence = input.Insert(input.LastIndexOf('}'), ",\"packageEvidence\":{\"status\":\"Verified\"}");
        var result = await run.InvokeAsync(suppliedEvidence, "preview", run.RunId);

        AssertError(result, "preview", "MalformedInput", AgentCommandExitCodes.MalformedInput);
        AssertPackageObservationCount(run, requests, observations, 0);
        Assert.Empty(run.State.RevisionPreviews);
    }

    /// <summary>Keeps sealed parameter values out of the entire preview output.</summary>
    [Fact]
    public async Task PackageEvidence_SealedParameter_IsAbsentFromPreview()
    {
        const string sentinel = "sealed-package-evidence-preview-sentinel";
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests,
            configureSpec: spec => spec with
            {
                ToolSettings = spec.ToolSettings with { Parameters = new Dictionary<string, string> { ["fixtureParameter"] = sentinel } },
            });
        await run.InitAsync();
        var observations = run.State.GetChargedCost().Observations;

        var preview = await PreviewPackageStatusAsync(run, Change(run.InitialId, removes: [Card(Cut)]), "Verified");
        AssertPackageObservationCount(run, requests, observations, 1);
        Assert.DoesNotContain(sentinel, preview.GetRawText());
    }

    private static async Task<JsonElement> PreviewPackageStatusAsync(
        Fixture run, string input, string status, string? reason = null, string? runId = null)
    {
        var preview = AssertOk(await run.InvokeAsync(input, "preview", runId ?? run.RunId), "preview");
        var verification = preview.GetProperty("data").GetProperty("packageVerification");
        AssertPackageVerification(verification, status, reason);
        return preview;
    }

    private static void AssertPackageVerification(JsonElement verification, string status, string? reason = null)
    {
        Assert.True(Text(verification, "status") == status
            && (verification.TryGetProperty("reason", out var actualReason)
                ? actualReason.GetString() == reason
                : reason is null),
            $"Expected package verification status {status} and reason {reason ?? "<none>"}. Actual: {verification.GetRawText()}.");
    }

    private static int SpellbookRequestCount(ConcurrentQueue<Uri> requests) =>
        requests.Count(uri => uri.Host == "backend.commanderspellbook.com");

    private static void AssertPackageObservationCount(Fixture run, ConcurrentQueue<Uri> requests, int before, int count)
    {
        Assert.Equal(count, SpellbookRequestCount(requests));
        Assert.Equal(before + count, run.State.GetChargedCost().Observations);
    }

    private static void AssertPackageScanReason(JsonElement preview, string reason) =>
        Assert.Equal(reason, Assert.Single(preview.GetProperty("data").GetProperty("packageVerification").GetProperty("scanReasons")
            .EnumerateArray()).GetString());

    private static void AssertPackageGatePassed(JsonElement preview) =>
        Assert.Contains(preview.GetProperty("data").GetProperty("evaluation").GetProperty("gates").EnumerateArray(), gate =>
            Text(gate, "status") == "Passed"
            && Text(gate, "reason") == "Common deck validation and required package checks passed.");

    private static string PackageWitnessResponse() =>
        AgentComboInventoryTests.ProofResponse([AgentComboInventoryTests.ProofRow(1, "Sol Ring", "Voltaic Key")]);
}
