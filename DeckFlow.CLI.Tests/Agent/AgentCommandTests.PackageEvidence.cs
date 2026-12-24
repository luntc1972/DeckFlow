using System.Collections.Concurrent;
using System.Net.Http;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Tests.Agent.Fixtures;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    /// <summary>Verifies a sealed Spellbook package on preview and applies a Trim cut outside the package.</summary>
    [Fact]
    public async Task PackageEvidence_TrimUnrelatedCut_PreviewVerifiesAndApplySucceeds()
    {
        var ring = Guid.NewGuid();
        var key = Guid.NewGuid();
        using var run = CreatePackageEvidenceFixture(ring, key, new());
        await run.InitAsync();

        var preview = AssertOk(await run.InvokeAsync(Change(run.InitialId, removes: [Card(Cut)]),
            "preview", run.RunId), "preview");
        var data = preview.GetProperty("data");
        Assert.Contains(data.GetProperty("evaluation").GetProperty("gates").EnumerateArray(), gate =>
            Text(gate, "status") == "Passed"
            && Text(gate, "reason") == "Common deck validation and required package checks passed.");
        AssertPackageVerification(data.GetProperty("packageVerification"), "Verified");

        AssertOk(await run.InvokeAsync("", "apply", run.RunId, Text(preview, "previewId")), "apply");
    }

    /// <summary>Skips the provider when the candidate omits a required package card.</summary>
    [Fact]
    public async Task PackageEvidence_CutPackageCard_DoesNotObserve()
    {
        var ring = Guid.NewGuid();
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(ring, Guid.NewGuid(), requests);
        await run.InitAsync();

        var preview = AssertOk(await run.InvokeAsync(Change(run.InitialId, removes: [Card(ring)]),
            "preview", run.RunId), "preview");
        var verification = preview.GetProperty("data").GetProperty("packageVerification");
        AssertPackageVerification(verification, "NotAttempted", "PackageCardsMissing");
        Assert.Empty(requests);
    }

    /// <summary>Reports an unsupported quantity without observing and blocks apply.</summary>
    [Fact]
    public async Task PackageEvidence_QuantityAboveOne_DoesNotObserveAndBlocksApply()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests, twoBasicLands: true);
        await run.InitAsync();

        var preview = AssertOk(await run.InvokeAsync(Change(run.InitialId, removes: [Card(Cut)]),
            "preview", run.RunId), "preview");
        var verification = preview.GetProperty("data").GetProperty("packageVerification");
        AssertPackageVerification(verification, "Unsupported", "QuantityAboveOne");
        Assert.Contains(preview.GetProperty("data").GetProperty("evaluation").GetProperty("gates").EnumerateArray(), gate =>
            Text(gate, "status") == "Unknown" && Text(gate, "reason") == "Required package 'ring-and-key' lacks verification.");
        var apply = await run.InvokeAsync("", "apply", run.RunId, Text(preview, "previewId"));
        Assert.Equal(AgentCommandExitCodes.Rejected, apply.Code);
        AssertEnvelope(apply.Json, "apply", false);
        Assert.Equal(run.InitialId, run.State.CurrentRevisionId);
        Assert.Empty(requests);
    }

    /// <summary>Skips observation and its charge when evidence is optional.</summary>
    [Fact]
    public async Task PackageEvidence_NoRequiredEvidence_DoesNotObserveOrCharge()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests, requiresEvidence: false);
        await run.InitAsync();
        var observations = run.State.GetChargedCost().Observations;

        var preview = AssertOk(await run.InvokeAsync(Change(run.InitialId, removes: [Card(Cut)]),
            "preview", run.RunId), "preview");
        AssertPackageVerification(preview.GetProperty("data").GetProperty("packageVerification"), "NotRequired");
        Assert.Empty(requests);
        Assert.Equal(observations, run.State.GetChargedCost().Observations);
    }

    /// <summary>Refuses the preview candidate as a target of the observe command in Trim mode.</summary>
    [Fact]
    public async Task PackageEvidence_ObserveVerbRefusesCandidateOutsideAnalyze()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests, requiresEvidence: false);
        await run.InitAsync();

        var preview = AssertOk(await run.InvokeAsync(Change(run.InitialId, removes: [Card(Cut)]),
            "preview", run.RunId), "preview");
        var observation = await run.InvokeAsync("", "observe", run.RunId, "spellbook",
            "--revision", Text(preview, "revisionId"));
        AssertError(observation, "observe", nameof(AgentErrorCode.StaleRevision), AgentCommandExitCodes.Rejected);
        Assert.Empty(requests);
    }

    /// <summary>Reuses the pinned result and evaluation on replay without another observation.</summary>
    [Fact]
    public async Task PackageEvidence_ReplayVerifiedPreview_ReusesEvaluationWithoutObservingOrCharging()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = CreatePackageEvidenceFixture(Guid.NewGuid(), Guid.NewGuid(), requests);
        await run.InitAsync();
        var observations = run.State.GetChargedCost().Observations;
        var input = Change(run.InitialId, removes: [Card(Cut)]);

        var first = AssertOk(await run.InvokeAsync(input, "preview", run.RunId), "preview");
        var data = first.GetProperty("data");
        AssertPackageVerification(data.GetProperty("packageVerification"), "Verified");
        // Why: Proof mode also resolves card names through Scryfall, so only Spellbook requests are counted here.
        Assert.Single(requests, uri => uri.Host == "backend.commanderspellbook.com");
        var sent = requests.Count;
        Assert.Equal(observations + 1, run.State.GetChargedCost().Observations);

        var replay = AssertOk(await run.InvokeAsync(input, "preview", run.RunId), "preview");
        var replayData = replay.GetProperty("data");
        Assert.Equal(Text(first, "previewId"), Text(replay, "previewId"));
        Assert.Equal(data.GetProperty("evaluation").GetRawText(), replayData.GetProperty("evaluation").GetRawText());
        Assert.Equal(data.GetProperty("packageVerification").GetRawText(),
            replayData.GetProperty("packageVerification").GetRawText());
        Assert.Equal(sent, requests.Count);
        Assert.Equal(observations + 1, run.State.GetChargedCost().Observations);
    }

    private static Fixture CreatePackageEvidenceFixture(Guid ring, Guid key, ConcurrentQueue<Uri> requests,
        bool twoBasicLands = false, bool requiresEvidence = true,
        Func<AgentCommandRunSpec, AgentCommandRunSpec>? configureSpec = null,
        Func<HttpResponseMessage>? spellbookResponse = null, Guid? extraCard = null,
        bool requiredConditions = false, int observations = 10, int candidateRequestCap = AgentCostTable.MaxNestedRequests,
        Fixture? reopen = null, ICanonicalCardNameResolver? spellbookNames = null,
        AgentGoalEvidenceProducerFixture? goalEvidenceProducer = null)
    {
        const string ringName = "Sol Ring";
        const string keyName = "Voltaic Key";
        var response = AgentComboInventoryTests.ProofResponse(
            [AgentComboInventoryTests.ProofRow(1, ringName, keyName)]);

        var cards = new Dictionary<Guid, AgentCommandRunSpec.CardIdentity>
        {
            [Commander] = new() { Name = "Fixture Commander" },
            [Land] = new() { Name = "Island" },
            [Cut] = new() { Name = "Fixture Cut" },
            [ring] = new() { Name = ringName },
            [key] = new() { Name = keyName },
        };
        if (extraCard is { } extra)
        {
            cards.Add(extra, new() { Name = "Fixture Extra" });
        }

        return new Fixture(
            observations: observations,
            candidateRequestCap: candidateRequestCap,
            reopen: reopen,
            goalEvidenceProducer: goalEvidenceProducer,
            spellbookNames: spellbookNames,
            providers:
            [
                new AgentProviderPermission { Provider = AgentProvider.Spellbook, AllowedData = [AgentProviderData.CardName] },
                new AgentProviderPermission { Provider = AgentProvider.Scryfall, AllowedData = [AgentProviderData.CardName] },
            ],
            requests: requests,
            fullDeck: cards,
            configureSpec: spec => Configure(spec with
            {
                InitialDeck = spec.InitialDeck.Select(card => card.CardId == Land ? Card(Land, twoBasicLands ? 2 : 97) : card)
                    .ToArray(),
                Constraints = new AgentConstraints
                {
                    RequiredPackages =
                    [
                        new AgentRequiredPackage
                        {
                            Id = "ring-and-key",
                            Cards = [twoBasicLands ? Card(Land, 2) : Card(ring), Card(key)],
                            RequiresSpellbookEvidence = requiresEvidence,
                            RequiredConditions = requiredConditions ? ["An opponent controls an artifact."] : [],
                        },
                    ],
                },
            }),
            candidateTransport: () => new DeckToolTransport(requests, cards,
                spellbookResponse: () => spellbookResponse?.Invoke() ?? Response(response)));

        AgentCommandRunSpec Configure(AgentCommandRunSpec spec) => configureSpec?.Invoke(spec) ?? spec;
    }
}
