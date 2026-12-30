using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Tests.Agent.Fixtures;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    private const string RoleCountRulingsCard = "Fixture Cut";
    private const string RoleCountRulingsFingerprintProblem = "incompatible source fingerprints";

    /// <summary>Counts a retained card in both revisions when its saved ruling adds the goal's role.</summary>
    [Fact]
    public async Task Preview_NamedDeckRuling_CountsRetainedCard()
    {
        using var producer = new AgentRoleCountProducerFixture();
        using var control = CreateRoleCountRulingsRun();
        using var ruled = CreateRoleCountRulingsRun();
        ConfigureCutLabRulingsFolder(control);
        var folder = ConfigureCutLabRulingsFolder(ruled);
        await control.InitAsync();
        await ruled.InitAsync();
        SaveCutLabRuling(ruled, folder, RoleCountRulingsCard);

        var withoutRuling = await InvokeRoleCountRulingsPreviewAsync(control, producer);
        var withRuling = await InvokeRoleCountRulingsPreviewAsync(ruled, producer);

        Assert.Equal(0m, RoleCountRulingsEvidence(control, control.InitialId).Result?.Value);
        Assert.Equal(0m, RoleCountRulingsEvidence(control, withoutRuling.GetProperty("revisionId").GetGuid()).Result?.Value);
        var baseline = RoleCountRulingsEvidence(ruled, ruled.InitialId);
        var candidate = RoleCountRulingsEvidence(ruled, withRuling.GetProperty("revisionId").GetGuid());
        Assert.Equal(1m, baseline.Result?.Value);
        Assert.Equal(1m, candidate.Result?.Value);
        Assert.NotNull(baseline.Fingerprint.ResponseHash);
        Assert.Equal(baseline.Fingerprint.ResponseHash, candidate.Fingerprint.ResponseHash);
    }

    /// <summary>Refuses to apply a hard-goal preview when its candidate and refreshed baseline used different rulings.</summary>
    [Fact]
    public async Task Apply_ChangedDeckRulings_RejectsIncompatibleRoleEvidence()
    {
        using var producer = new AgentRoleCountProducerFixture();
        using var run = CreateRoleCountRulingsRun(floor: 0);
        var folder = ConfigureCutLabRulingsFolder(run);
        await run.InitAsync();
        var first = await InvokeRoleCountRulingsPreviewAsync(run, producer);

        SaveCutLabRuling(run, folder, RoleCountRulingsCard);
        var second = await InvokeRoleCountRulingsPreviewAsync(run, producer, removeRuledCard: true);

        var firstId = first.GetProperty("revisionId").GetGuid();
        Assert.NotEqual(firstId, second.GetProperty("revisionId").GetGuid());
        Assert.NotEqual(RoleCountRulingsEvidence(run, firstId).Fingerprint.ResponseHash,
            RoleCountRulingsEvidence(run, run.InitialId).Fingerprint.ResponseHash);

        var previewId = Text(first, "previewId");
        var result = await run.InvokeAsync("", "apply", run.RunId, previewId);
        AssertError(result, "apply", nameof(AgentErrorCode.RevisionEvidenceMissing), AgentCommandExitCodes.Rejected);
        var preview = Require(run.Store.ReadRevisionPreview(run.RunId, previewId));
        var goal = Assert.Single(preview.Evaluation.Goals);
        Assert.Equal(AgentGoalEvaluationStatus.Unknown, goal.Status);
        Assert.Contains(RoleCountRulingsFingerprintProblem, goal.Reason);
        Assert.Equal(run.InitialId, run.State.CurrentRevisionId);
    }

    /// <summary>Reports two analyze previews as incomparable when their role counts used different rulings.</summary>
    [Fact]
    public async Task Compare_DifferentDeckRulings_ReportsIncomparableVersions()
    {
        using var producer = new AgentRoleCountProducerFixture();
        using var run = CreateRoleCountRulingsRun(mode: AgentMode.Analyze);
        var folder = ConfigureCutLabRulingsFolder(run);
        await run.InitAsync();
        var first = await InvokeRoleCountRulingsPreviewAsync(run, producer);

        SaveCutLabRuling(run, folder, RoleCountRulingsCard);
        var second = await InvokeRoleCountRulingsPreviewAsync(run, producer, removeRuledCard: true);

        var firstId = first.GetProperty("revisionId").GetGuid();
        var secondId = second.GetProperty("revisionId").GetGuid();
        var reply = AssertOk(await run.InvokeAsync("", "compare", run.RunId), "compare");
        var comparison = Assert.IsType<AgentAnalyzeResult>(reply.GetProperty("data")
            .Deserialize<AgentAnalyzeResult>(AgentCommandJson.Output));
        Assert.Contains(comparison.Ranking, group => group.Relation == AgentAnalyzeRankingRelation.Incomparable
            && group.VersionIds.Contains(firstId) && group.VersionIds.Contains(secondId));
        var finding = Assert.Single(comparison.Unknowns, item =>
            (item.VersionId == firstId && item.ComparedToVersionId == secondId)
            || (item.VersionId == secondId && item.ComparedToVersionId == firstId));
        Assert.Contains(RoleCountRulingsFingerprintProblem, finding.Reason);
    }

    /// <summary>Reuses a preview while rulings are current and charges one observation when the ruling changes.</summary>
    [Fact]
    public async Task Preview_ChangedDeckRuling_RemeasuresOnce()
    {
        using var producer = new AgentRoleCountProducerFixture();
        using var run = CreateRoleCountRulingsRun();
        var folder = ConfigureCutLabRulingsFolder(run);
        await run.InitAsync();
        var first = await InvokeRoleCountRulingsPreviewAsync(run, producer);
        Assert.Equal(0m, RoleCountRulingsGoal(first).GetProperty("measurement").GetProperty("after").GetDecimal());
        var charged = run.State.GetChargedCost();

        var unchanged = await InvokeRoleCountRulingsPreviewAsync(run, producer);
        Assert.Equal(first.GetProperty("data").GetProperty("evaluation").GetRawText(),
            unchanged.GetProperty("data").GetProperty("evaluation").GetRawText());
        Assert.Equal(charged, run.State.GetChargedCost());

        SaveCutLabRuling(run, folder, RoleCountRulingsCard);
        var replay = await InvokeRoleCountRulingsPreviewAsync(run, producer);

        Assert.Equal(Text(first, "previewId"), Text(replay, "previewId"));
        Assert.Equal(1m, RoleCountRulingsGoal(replay).GetProperty("measurement").GetProperty("after").GetDecimal());
        Assert.Equal(charged with { Observations = charged.Observations + 1 }, run.State.GetChargedCost());
    }

    /// <summary>Returns the stored count successfully when changed rulings cannot be measured within the budget.</summary>
    [Fact]
    public async Task Preview_ChangedDeckRulingWithExhaustedBudget_ReturnsStoredCount()
    {
        using var producer = new AgentRoleCountProducerFixture();
        using var run = CreateRoleCountRulingsRun(observations: 1);
        var folder = ConfigureCutLabRulingsFolder(run);
        await run.InitAsync();
        var first = await InvokeRoleCountRulingsPreviewAsync(run, producer);
        Assert.Equal(0m, RoleCountRulingsGoal(first).GetProperty("measurement").GetProperty("after").GetDecimal());
        Assert.Equal(1, run.State.GetChargedCost().Observations);

        SaveCutLabRuling(run, folder, RoleCountRulingsCard);
        var replay = await InvokeRoleCountRulingsPreviewAsync(run, producer);

        Assert.Equal(Text(first, "previewId"), Text(replay, "previewId"));
        Assert.Equal(0m, RoleCountRulingsGoal(replay).GetProperty("measurement").GetProperty("after").GetDecimal());
        Assert.Equal(1, run.State.GetChargedCost().Observations);
    }

    private static Fixture CreateRoleCountRulingsRun(int observations = 10, decimal? floor = null,
        AgentMode mode = AgentMode.Tune)
    {
        var run = new Fixture(complete: true, goals: [AgentAnalyzeWorkflowFixture.RoleGoal(floor)], observations: observations,
            providers:
            [
                new AgentProviderPermission
                {
                    Provider = AgentProvider.Scryfall,
                    AllowedData = [AgentProviderData.CardName]
                }
            ],
            fullDeck: new Dictionary<Guid, AgentCommandRunSpec.CardIdentity>
            {
                [AgentCommandTests.Commander] = new() { Name = "Fixture Commander" },
                [Land] = new() { Name = "Island" },
                [Cut] = new() { Name = RoleCountRulingsCard },
                [FullDeckOversizedExtra] = new() { Name = "Fixture Other" }
            },
            configureSpec: spec => spec with
            {
                Mode = mode,
                DeckName = RulingFixture.DeckName,
                ToolSettings = mode == AgentMode.Analyze
                    ? spec.ToolSettings with
                    {
                        Parameters = new Dictionary<string, string> { [AgentToolSettings.AnalyzeMaxLineageDepth] = "4" }
                    }
                    : spec.ToolSettings,
                InitialDeck =
                [
                    Card(AgentCommandTests.Commander, zone: AgentZone.CommandZone),
                    Card(Land, 97), Card(Cut), Card(FullDeckOversizedExtra)
                ]
            });
        run.Clock.Now = AgentWorkflowFixture.Now;
        return run;
    }

    private static async Task<JsonElement> InvokeRoleCountRulingsPreviewAsync(
        Fixture run, AgentRoleCountProducerFixture producer, bool removeRuledCard = false)
    {
        var change = Change(run.InitialId, [Card(Land)], [Card(removeRuledCard ? Cut : FullDeckOversizedExtra)]);
        return AssertOk(await run.InvokeWithGoalEvidenceFactoryAsync(change,
            rulings => producer.Create(run.Store, AgentCommandSession.ReadCatalog(run.Store, run.State).Names,
                deckRulings: rulings), "preview", run.RunId), "preview");
    }

    private static AgentEvidence<AgentGoalObservation> RoleCountRulingsEvidence(Fixture run, Guid revisionId) =>
        Assert.IsType<AgentEvidence<AgentGoalObservation>>(Assert.Single(run.State.GoalMeasurements[revisionId].Values).Evidence);

    private static JsonElement RoleCountRulingsGoal(JsonElement preview) =>
        Assert.Single(preview.GetProperty("data").GetProperty("evaluation").GetProperty("goals").EnumerateArray());
}
