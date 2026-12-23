using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Analysis.Packets;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Analysis;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    private const string AnalysisScoreFlag = "analysis.multi-axis-score";

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public async Task Observe_AnalysisScoreFlagAbsentOrFalse_RejectsWithoutCharging(bool? scoreFlag)
    {
        var tools = new DeckToolFakes();
        using var run = AnalysisFixture(tools, scoreFlag);
        await run.InitAsync();
        var before = run.State;
        var flags = before.RunSpec.ToolSettings.FeatureFlags;
        Assert.Equal(scoreFlag, flags.TryGetValue(AnalysisScoreFlag, out var enabled) ? enabled : (bool?)null);

        var response = await run.InvokeAsync("", await DeckToolArgsAsync(run, "analysis"));

        AssertError(response, "observe", nameof(AgentErrorCode.ObservationUnsupported), AgentCommandExitCodes.Rejected);
        var message = Text(response.Json.GetProperty("error"), "message");
        Assert.Contains(AnalysisScoreFlag, message);
        Assert.Contains("before init", message);
        var after = run.State;
        Assert.Equal(before.GetChargedCost().Observations, after.GetChargedCost().Observations);
        Assert.Empty(after.Reservations);
        Assert.Equal(before.BlobHashes.ToArray(), after.BlobHashes.ToArray());
        Assert.Null(tools.AnalysisRequest);
    }

    [Fact]
    public async Task Observe_AnalysisScoreFlagFalse_WithCachedEvidence_RejectsWithoutCharging()
    {
        using var enabledRun = AnalysisFixture(new DeckToolFakes(), true);
        await enabledRun.InitAsync();
        var evidence = Assert.IsType<AgentEvidence<ObservedAnalysis>>(
            await enabledRun.ObserveDeckToolAsync("analysis"));
        Assert.NotNull(evidence.Result!.Coverage);
        var (_, enabledKey) = await PrepareCachedAnalysisAsync(enabledRun, evidence);
        Assert.Equal(Assert.Single(enabledRun.State.ObservationCache).Key, enabledKey);

        var tools = new DeckToolFakes();
        using var run = AnalysisFixture(tools, false);
        await run.InitAsync();
        var (cachedEvidence, cacheKey) = await PrepareCachedAnalysisAsync(run, evidence);
        var reservation = Require(run.Store.Reserve(run.RunId, AgentOperation.Observe));
        Require(run.Store.Complete(run.RunId, reservation.ReservationId, AgentReservationStatus.Succeeded,
            cachedEvidence with { EvidenceId = reservation.ReservationId }, null, cacheKey));
        var before = run.State;
        var cacheEntry = Assert.Single(before.ObservationCache);
        Assert.Equal(cacheKey, cacheEntry.Key);

        var response = await run.InvokeAsync("", await DeckToolArgsAsync(run, "analysis"));

        AssertError(response, "observe", nameof(AgentErrorCode.ObservationUnsupported), AgentCommandExitCodes.Rejected);
        var after = run.State;
        Assert.Equal(before.GetChargedCost(), after.GetChargedCost());
        Assert.Equal(cacheEntry, Assert.Single(after.ObservationCache));
        Assert.Equal(before.BlobHashes.ToArray(), after.BlobHashes.ToArray());
        Assert.Equal(before.Reservations.ToArray(), after.Reservations.ToArray());
        Assert.Null(tools.AnalysisRequest);
    }

    [Fact]
    public async Task Observe_AnalysisScoreFlagTrue_SucceedsAndChargesOnce()
    {
        var tools = new DeckToolFakes();
        using var run = AnalysisFixture(tools, true);
        await run.InitAsync();
        var before = run.State;
        Assert.True(before.RunSpec.ToolSettings.FeatureFlags[AnalysisScoreFlag]);

        var response = await run.InvokeAsync("", await DeckToolArgsAsync(run, "analysis"));

        AssertOk(response, "observe");
        Assert.Equal(before.GetChargedCost().Observations + 1, run.State.GetChargedCost().Observations);
        Assert.NotNull(tools.AnalysisRequest);
    }

    [Theory]
    [InlineData("bracket")]
    [InlineData("manabase")]
    public async Task Observe_OtherDeckToolWithAnalysisScoreFlagAbsent_Succeeds(string tool)
    {
        using var run = new Fixture(deckTools: new DeckToolFakes(new BracketToolFake()));
        await run.InitAsync();
        Assert.False(run.State.RunSpec.ToolSettings.FeatureFlags.ContainsKey(AnalysisScoreFlag));

        AssertOk(await run.InvokeAsync("", await DeckToolArgsAsync(run, tool)), "observe");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Observe_AnalysisWithoutScore_IsProvisionalAndCharged(bool hasInputCoverage)
    {
        var tools = new DeckToolFakes
        {
            AnalysisScore = null,
            AnalysisScoreCoverage = hasInputCoverage ? new(AnalysisComboDataCoverage.Complete, 2, 2) : null,
        };
        using var run = AnalysisFixture(tools, true);
        await run.InitAsync();

        var evidence = Assert.IsType<AgentEvidence<ObservedAnalysis>>(await run.ObserveDeckToolAsync("analysis"));

        Assert.Equal(AgentEvidenceCompleteness.Partial, evidence.Completeness);
        Assert.False(evidence.CanAssessRequiredGoal());
        Assert.Equal(1, run.State.GetChargedCost().Observations);
        var analysis = Assert.IsType<ObservedAnalysis>(evidence.Result);
        Assert.Null(analysis.PowerBand);
        var coverage = Assert.IsType<ObservedAnalysisCoverage>(analysis.Coverage);
        Assert.True(coverage.Provisional);
        string[] expectedReasons = hasInputCoverage
            ? ["score-unavailable"]
            : ["combo-data-unknown", "card-resolution-unknown", "score-unavailable"];
        Assert.Equal(expectedReasons, coverage.ReasonCodes);
        Assert.Equal(hasInputCoverage ? "complete" : "unknown", coverage.ComboData);
        Assert.Equal(hasInputCoverage ? "complete" : "unknown", coverage.CardResolution);
        Assert.Equal(hasInputCoverage ? 2 : (int?)null, coverage.ResolvedCardCount);
        Assert.Equal(hasInputCoverage ? 2 : (int?)null, coverage.RequiredCardCount);
    }

    [Theory]
    [InlineData(AnalysisComboDataCoverage.Unavailable, "unavailable", "combo-data-unavailable")]
    [InlineData(AnalysisComboDataCoverage.Incomplete, "incomplete", "combo-data-incomplete")]
    [InlineData(AnalysisComboDataCoverage.Unknown, "unknown", "combo-data-unknown")]
    public async Task Observe_AnalysisWithIncompleteInputs_PreservesProvisionalBands(
        AnalysisComboDataCoverage comboData, string expectedComboData, string comboReason)
    {
        var tools = new DeckToolFakes { AnalysisScoreCoverage = new(comboData, 1, 3) };
        using var run = AnalysisFixture(tools, true);
        await run.InitAsync();

        var evidence = Assert.IsType<AgentEvidence<ObservedAnalysis>>(await run.ObserveDeckToolAsync("analysis"));

        Assert.Equal(AgentEvidenceCompleteness.Partial, evidence.Completeness);
        Assert.False(evidence.CanAssessRequiredGoal());
        var analysis = Assert.IsType<ObservedAnalysis>(evidence.Result);
        var score = Assert.IsType<DeckMultiAxisScore>(tools.AnalysisScore);
        Assert.Equal(score.PowerBand, analysis.PowerBand);
        Assert.Equal(score.SpeedBand, analysis.SpeedBand);
        Assert.Equal(score.ControlBand, analysis.ControlBand);
        Assert.Equal(score.ConsistencyBand, analysis.ConsistencyBand);
        var coverage = Assert.IsType<ObservedAnalysisCoverage>(analysis.Coverage);
        Assert.Equal(expectedComboData, coverage.ComboData);
        Assert.Equal("incomplete", coverage.CardResolution);
        Assert.Equal(1, coverage.ResolvedCardCount);
        Assert.Equal(3, coverage.RequiredCardCount);
        Assert.True(coverage.Provisional);
        string[] expectedReasons = [comboReason, "cards-unresolved"];
        Assert.Equal(expectedReasons, coverage.ReasonCodes);
    }

    [Fact]
    public async Task Observe_AnalysisWithUnknownCardResolution_ReportsReason()
    {
        var tools = new DeckToolFakes { AnalysisScoreCoverage = new(AnalysisComboDataCoverage.Complete, null, 2) };
        using var run = AnalysisFixture(tools, true);
        await run.InitAsync();

        var evidence = Assert.IsType<AgentEvidence<ObservedAnalysis>>(await run.ObserveDeckToolAsync("analysis"));

        Assert.Equal(AgentEvidenceCompleteness.Partial, evidence.Completeness);
        var analysis = Assert.IsType<ObservedAnalysis>(evidence.Result);
        Assert.NotNull(analysis.PowerBand);
        var coverage = Assert.IsType<ObservedAnalysisCoverage>(analysis.Coverage);
        Assert.Equal("unknown", coverage.CardResolution);
        Assert.True(coverage.Provisional);
        Assert.Equal("card-resolution-unknown", Assert.Single(coverage.ReasonCodes));
    }

    [Fact]
    public async Task Observe_AnalysisLegacyCache_IsReadableButOnlyCoverageEvidenceIsReused()
    {
        using var run = AnalysisFixture(new DeckToolFakes(), true);
        await run.InitAsync();
        var first = Assert.IsType<AgentEvidence<ObservedAnalysis>>(await run.ObserveDeckToolAsync("analysis"));
        var cache = Assert.Single(run.State.ObservationCache);
        var store = run.Store;
        var legacyJson = JsonSerializer.SerializeToNode(first, AgentCommandJson.Stored)!.AsObject();
        Assert.True(legacyJson["result"]!.AsObject().Remove("coverage"));
        var readable = legacyJson.Deserialize<AgentEvidence<ObservedAnalysis>>(AgentCommandJson.Stored);
        Assert.Null(Assert.IsType<ObservedAnalysis>(readable!.Result).Coverage);

        var reservation = Require(store.Reserve(run.RunId, AgentOperation.Observe));
        var legacy = legacyJson.Deserialize<AgentEvidence<JsonElement>>(AgentCommandJson.Stored)! with
        {
            EvidenceId = reservation.ReservationId,
        };
        Require(store.Complete(run.RunId, reservation.ReservationId, AgentReservationStatus.Succeeded,
            legacy, null, cache.Key));
        var legacyHash = run.State.ObservationCache[cache.Key];

        var fresh = Assert.IsType<AgentEvidence<ObservedAnalysis>>(await run.ObserveDeckToolAsync("analysis"));
        Assert.Null(fresh.ReusedEvidenceId);
        Assert.NotNull(fresh.Result!.Coverage);
        Assert.Equal(first.Fingerprint, fresh.Fingerprint);
        Assert.Equal(2, run.ProviderCalls);
        var storedLegacy = store.ReadBlob(run.RunId, legacyHash);
        Assert.Null(storedLegacy.Error);
        Assert.False(storedLegacy.Value.GetProperty("result").TryGetProperty("coverage", out _));

        var reused = Assert.IsType<AgentEvidence<ObservedAnalysis>>(await run.ObserveDeckToolAsync("analysis"));
        Assert.Equal(fresh.EvidenceId, reused.ReusedEvidenceId);
        Assert.Equal(fresh.Fingerprint, reused.Fingerprint);
        Assert.Equal(2, run.ProviderCalls);
    }

    private static async Task<(AgentEvidence<ObservedAnalysis> Evidence, string Key)> PrepareCachedAnalysisAsync(
        Fixture run, AgentEvidence<ObservedAnalysis> evidence)
    {
        var state = run.State;
        var revision = Require(run.Store.ReadRevision(run.RunId, state.CurrentRevisionId));
        var settings = state.RunSpec.ToolSettings with { Parameters = new Dictionary<string, string>() };
        var fingerprint = evidence.Fingerprint with
        {
            LocalVersion = AgentLocalFingerprint.Hash(new
            {
                ProviderPolicyVersion = 2,
                FeatureFlags = settings.FeatureFlags.OrderBy(flag => flag.Key, StringComparer.Ordinal).ToArray(),
                CutLabCategoryMode = (object?)null,
                CutLabStructuralMode = (int?)null,
            }),
            // The cache key uses the endpoint before provider contacts update the evidence.
            RemoteEndpoint = "https://api.scryfall.com/",
            ResponseHash = null,
            ResponseObservedAt = null,
        };
        var cachedEvidence = evidence with
        {
            DeckRevisionId = revision.RevisionId,
            DeckHash = revision.DeckHash,
            IntentRevisionId = revision.IntentRevisionId,
            Settings = settings,
            Fingerprint = fingerprint,
        };

        // The disabled run cannot generate a key through Observe. Check this fixture's inputs against
        // the key written by the enabled run before using them to seed the disabled run.
        var key = AgentLocalFingerprint.Hash(new
        {
            cachedEvidence.SchemaVersion,
            cachedEvidence.Tool,
            cachedEvidence.DeckRevisionId,
            cachedEvidence.IntentRevisionId,
            cachedEvidence.ParameterHash,
            cachedEvidence.Settings,
            cachedEvidence.Fingerprint,
            ContextHash = AgentLocalFingerprint.Hash(new
            {
                DataDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(run.Root)),
                ContentRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AgentToolInvocation.DefaultContentRoot)),
                CategoryOrigin = (string?)null,
            }),
            FlagsHash = await AgentLocalFingerprint.ReadAsync(run.Root, "feedback.db", CancellationToken.None),
        });
        return (cachedEvidence, key);
    }

    private static Fixture AnalysisFixture(DeckToolFakes tools, bool? scoreFlag)
    {
        return new Fixture(deckTools: tools, configureSpec: spec => scoreFlag is bool enabled
            ? spec with
            {
                ToolSettings = spec.ToolSettings with
                {
                    FeatureFlags = new Dictionary<string, bool> { [AnalysisScoreFlag] = enabled }
                }
            }
            : spec);
    }
}
