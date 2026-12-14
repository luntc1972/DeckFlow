using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Tests.Agent.Fixtures;
using Xunit;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Verifies analyze initialization, proposal lineage, and store operation guards.</summary>
public sealed class AgentAnalyzeTests
{
    /// <summary>Analyze initialization accepts an incomplete initial deck.</summary>
    [Fact]
    public void Init_AnalyzeMode_NoFinalCountRequired()
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Analyze, Deck(99)));

        Assert.Equal(AgentMode.Analyze, run.State.RunSpec.Mode);
        Assert.Equal(99, run.Initial.Entries.Sum(entry => entry.Quantity));
        Assert.Equal(run.Initial.RevisionId, run.State.CurrentRevisionId);
    }

    /// <summary>Analyze shares Tune's defaults and commander checks and requires a bounded depth seal.</summary>
    [Fact]
    public void Init_AnalyzeMode_TuneBatchDefaultsAndCommanderChecks()
    {
        var request = Request(AgentMode.Analyze, Deck(100)) with { BatchLimits = null };
        var tune = Request(AgentMode.Tune, request.InitialDeck) with { BatchLimits = null };
        var spec = Assert.IsType<AgentRunSpec>(Initialize(request).Spec);
        Assert.Equal(5, spec.Authorization.BatchLimits.Adds);
        Assert.Equal(5, spec.Authorization.BatchLimits.Removes);
        Assert.Equal(Assert.IsType<AgentRunSpec>(Initialize(tune).Spec).Authorization.BatchLimits,
            spec.Authorization.BatchLimits);

        var misplaced = new[] { Card(Commander), Card(Island, 99) };
        var tuneError = Initialize(tune with { InitialDeck = misplaced }).Error;
        Assert.Equal(AgentErrorCode.InvalidRunInput, tuneError);
        Assert.Equal(tuneError, Initialize(request with { InitialDeck = misplaced }).Error);

        Assert.Equal(AgentErrorCode.InvalidRunInput, Initialize(request with { ToolSettings = new AgentToolSettings() }).Error);
        foreach (var invalid in new[] { 0, 17 })
        {
            Assert.Equal(AgentErrorCode.InvalidRunInput, Initialize(WithDepth(request, invalid)).Error);
        }
        foreach (var valid in new[] { 1, 16 })
        {
            Assert.Null(Initialize(WithDepth(request, valid)).Error);
        }
        Assert.Equal(AgentErrorCode.InvalidRunInput, Initialize(WithDepth(tune, 1)).Error);
    }

    /// <summary>Analyze rejects revision mutation and finalization before reserving or charging.</summary>
    [Fact]
    public void Analyze_StoreApplyAndFinish_Reject()
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Analyze, Deck(100)));
        var preview = run.Preview([Card(Id(1))], [Card(Island)]);
        var initialId = run.Initial.RevisionId;
        var candidate = preview.Candidate.Revision;
        var before = run.State;

        Assert.Equal(AgentErrorCode.AnalyzeOperationUnavailable, run.Store.Apply(run.RunId, initialId, candidate).Error);
        Assert.Equal(AgentErrorCode.AnalyzeOperationUnavailable, run.Store.Finish(run.RunId, candidate.RevisionId).Error);
        Assert.Equal(AgentErrorCode.AnalyzeOperationUnavailable, run.Store.Rollback(run.RunId, initialId).Error);
        Assert.Equal(AgentErrorCode.AnalyzeOperationUnavailable, run.Workflow.Apply(run.RunId, preview.Id).Error);
        Assert.Equal(AgentErrorCode.AnalyzeOperationUnavailable, run.Workflow.Finish(run.RunId).Error);
        Assert.Equal(AgentErrorCode.AnalyzeOperationUnavailable,
            run.Store.RestoreAncestor(run.RunId, initialId, initialId, userAuthorized: false,
                (_, _, _) => throw new InvalidOperationException("Analyze rollback must reject before assessment.")).Error);

        var after = run.State;
        Assert.Equal(before.GetChargedCost(), after.GetChargedCost());
        Assert.Equal(before.Reservations.ToArray(), after.Reservations.ToArray());
        Assert.Equal(initialId, after.CurrentRevisionId);
        Assert.Null(after.Finalization);
    }

    /// <summary>Analyze records a candidate's parent and depth when the base is already a preview.</summary>
    [Fact]
    public void Analyze_PreviewFromPreview_RecordsLineage()
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Analyze, Deck(100)));
        var firstId = run.Preview([Card(Id(1))], [Card(Island)]).Candidate.Revision.RevisionId;
        var second = Value(run.ProposeFrom(firstId, [Card(Id(2))], [Card(Island)])).Candidate.Revision;

        var versions = run.State.AnalyzeVersions;
        Assert.Equal(run.Initial.RevisionId, versions[firstId].ParentVersionId);
        Assert.Equal(1, versions[firstId].Depth);
        Assert.Equal(firstId, versions[second.RevisionId].ParentVersionId);
        Assert.Equal(2, versions[second.RevisionId].Depth);
        Assert.Contains(second.Entries, entry => entry.CardId == Id(1));
        Assert.Equal(AgentErrorCode.RevisionNotFound, run.ProposeFrom(Id(999), [Card(Id(3))], [Card(Island)]).Error);
    }

    /// <summary>A completed analyze proposal is a readable snapshot without advancing the current revision.</summary>
    [Fact]
    public void Analyze_ProposalCompletion_IndexesSnapshotKeepsCurrent()
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Analyze, Deck(100)));
        var candidate = run.Preview([Card(Id(1))], [Card(Island)]).Candidate.Revision;

        var state = run.State;
        var version = Assert.Single(state.AnalyzeVersions).Value;
        Assert.Equal(candidate.RevisionId, version.VersionId);
        Assert.Equal(AgentAnalyzeVersionSource.Preview, version.Source);
        Assert.Equal(state.RevisionHashes[candidate.RevisionId], version.BlobHash);
        var stored = Value(run.Store.ReadRevision(run.RunId, candidate.RevisionId));
        Assert.Equal(candidate.RevisionId, stored.RevisionId);
        Assert.Equal(candidate.BaseRevisionId, stored.BaseRevisionId);
        Assert.Equal(candidate.DeckHash, stored.DeckHash);
        Assert.Equal(candidate.Entries.ToArray(), stored.Entries.ToArray());
        Assert.Equal(run.Initial.RevisionId, state.CurrentRevisionId);
        Assert.Equal(AgentReservationStatus.Succeeded, Assert.Single(state.Reservations).Status);
    }

    /// <summary>Reopened runs retain the lineage and can derive another version from it.</summary>
    [Fact]
    public void Analyze_Lineage_SurvivesReopen()
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Analyze, Deck(100)));
        var firstId = run.Preview([Card(Id(1))], [Card(Island)]).Candidate.Revision.RevisionId;
        var secondId = Value(run.ProposeFrom(firstId, [Card(Id(2))], [Card(Island)])).Candidate.Revision.RevisionId;
        var before = run.State.AnalyzeVersions.OrderBy(pair => pair.Key).ToArray();

        run.Reopen();

        Assert.Equal(before, run.State.AnalyzeVersions.OrderBy(pair => pair.Key).ToArray());
        var thirdId = Value(run.ProposeFrom(secondId, [Card(Id(3))], [Card(Island)])).Candidate.Revision.RevisionId;
        var third = run.State.AnalyzeVersions[thirdId];
        Assert.Equal(secondId, third.ParentVersionId);
        Assert.Equal(3, third.Depth);
    }

    /// <summary>Depth failures charge the proposal and a persisted parent cycle prevents reopen.</summary>
    [Fact]
    public void Analyze_LineageCycleOrDepthCap_Rejects()
    {
        using var run = new AgentWorkflowFixture(WithDepth(Request(AgentMode.Analyze, Deck(100)), 2));
        var firstId = run.Preview([Card(Id(1))], [Card(Island)]).Candidate.Revision.RevisionId;
        var secondId = Value(run.ProposeFrom(firstId, [Card(Id(2))], [Card(Island)])).Candidate.Revision.RevisionId;
        var before = run.State;

        Assert.Equal(AgentErrorCode.LineageDepthExceeded, run.ProposeFrom(secondId, [Card(Id(3))], [Card(Island)]).Error);
        var after = run.State;
        Assert.Equal(before.GetChargedCost().Proposals + 1, after.GetChargedCost().Proposals);
        Assert.Equal(AgentReservationStatus.Failed, after.Reservations[^1].Status);
        Assert.Equal(before.RevisionHashes.Count, after.RevisionHashes.Count);
        Assert.Equal(before.AnalyzeVersions.Count, after.AnalyzeVersions.Count);
        Assert.Equal(before.RevisionPreviews.Count, after.RevisionPreviews.Count);

        WriteParentCycle(run.StatePath, run.Initial.RevisionId, secondId);
        run.Reopen();
        var reopened = run.Store.Open(run.RunId);
        Assert.Null(reopened.Value);
        Assert.True(reopened.Error is AgentErrorCode.StateCorrupt or AgentErrorCode.LineageCycle);
    }

    /// <summary>Tune rejects a proposal based on an unapplied preview and does not index its snapshot.</summary>
    [Fact]
    public void Tune_PreviewFromPreview_Rejects()
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Tune, Deck(100)));
        var firstId = run.Preview([Card(Id(1))], [Card(Island)]).Candidate.Revision.RevisionId;
        var before = run.State;

        Assert.Equal(AgentErrorCode.StaleRevision, run.ProposeFrom(firstId, [Card(Id(2))], [Card(Island)]).Error);

        var after = run.State;
        Assert.Empty(after.AnalyzeVersions);
        Assert.Equal(run.Initial.RevisionId, Assert.Single(after.RevisionHashes).Key);
        Assert.Single(after.RevisionPreviews);
        Assert.Equal(before.GetChargedCost(), after.GetChargedCost());
    }

    private static AgentRunInitRequest WithDepth(AgentRunInitRequest request, int depth) => request with
    {
        ToolSettings = request.ToolSettings with
        {
            Parameters = new Dictionary<string, string> { ["analyze.maxLineageDepth"] = depth.ToString(CultureInfo.InvariantCulture) }
        }
    };

    private static void WriteParentCycle(string path, Guid initialId, Guid secondId)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var before = document.RootElement.GetProperty("payload").GetRawText();
        Assert.Equal(document.RootElement.GetProperty("sha256").GetString(),
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(before))));
        var after = before.Replace($"\"parentVersionId\":\"{initialId:D}\"",
            $"\"parentVersionId\":\"{secondId:D}\"", StringComparison.Ordinal);
        Assert.NotEqual(before, after);

        // Recompute the checksum so the edited payload reaches lineage validation.
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(after)));
        File.WriteAllText(path, $"{{\"sha256\":\"{hash}\",\"payload\":{after}}}");
    }
}
