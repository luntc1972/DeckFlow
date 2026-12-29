using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using Xunit;
using static DeckFlow.Core.Tests.Agent.AgentReadAssert;
using static DeckFlow.Core.Tests.Agent.AgentRunReaderFixture;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Verifies proposals and revision artifacts through a separate read-only store reader.</summary>
public sealed class AgentRunStoreReaderProposalTests
{
    /// <summary>Reads back the preview fields written by the workflow.</summary>
    [Fact]
    public void ReadProposals_PreviewStoredByWorkflow_MatchesStoredFields()
    {
        using var run = new AgentRunReaderFixture(Deck(100, Card(First)), AgentMode.Tune);
        var preview = run.Preview(adds: [Card(Second)], removes: [Card(First)]);

        var stored = Assert.Single(Ok(run.CreateReader().ReadProposals(run.RunGuid)));

        SameCanonicalJson(preview.Id, stored.PreviewId);
        SameCanonicalJson(run.State.RevisionPreviews[preview.Id], stored.BlobHash);
        SameCanonicalJson(preview, stored.Preview);
        SameCanonicalJson(preview.Changes.BaseRevisionId, stored.BaseRevisionId);
        SameCanonicalJson(preview.Candidate.Revision.RevisionId, stored.CandidateRevisionId);
    }

    /// <summary>A preview with an active base and no decision remains pending.</summary>
    [Fact]
    public void ReadProposals_PreviewOnCurrentRevision_MarksPending()
    {
        using var run = new AgentRunReaderFixture(Deck(101, Card(First)));
        run.Preview(removes: [Card(First)]);

        var stored = Assert.Single(Ok(run.CreateReader().ReadProposals(run.RunGuid)));

        SameCanonicalJson(AgentStoredProposalStatus.Pending, stored.Status);
        Assert.Null(stored.Decision);
    }

    /// <summary>Orders proposals by creation time before comparing preview identifiers.</summary>
    [Fact]
    public void ReadProposals_DifferentCreationTimes_OrdersByCreatedAt()
    {
        using var run = new AgentRunReaderFixture(Deck(101, Card(First), Card(Second)));
        var changes = new[] { First, Second }.Select(id => new AgentRevisionChangeSet
        {
            BaseRevisionId = run.Initial.RevisionId,
            Removes = [Card(id)]
        }).OrderByDescending(change => AgentRunStore.RevisionContentHash(change), StringComparer.Ordinal).ToArray();

        var first = run.Preview(removes: changes[0].Removes);
        run.AdvanceClock();
        var second = run.Preview(removes: changes[1].Removes);
        Assert.True(first.Candidate.Revision.CreatedAt < second.Candidate.Revision.CreatedAt);
        Assert.True(StringComparer.Ordinal.Compare(first.Id, second.Id) > 0);

        var proposals = Ok(run.CreateReader().ReadProposals(run.RunGuid));

        Assert.Equal(new[] { first.Id, second.Id }, proposals.Select(proposal => proposal.PreviewId).ToArray());
    }

    /// <summary>Applying a preview supersedes its undecided competitor.</summary>
    [Fact]
    public void ReadProposals_AfterApply_MarksAppliedAndSupersedesCompetitor()
    {
        using var run = new AgentRunReaderFixture(Deck(101, Card(First), Card(Second)));
        var preview = run.Preview(removes: [Card(First)]);
        var competitor = run.Preview(removes: [Card(Second)]);
        var applied = run.Apply(preview);

        var stored = Ok(run.CreateReader().ReadProposals(run.RunGuid));

        SameCanonicalJson(new[] { preview.Id, competitor.Id }.OrderBy(id => id, StringComparer.Ordinal).ToArray(),
            stored.Select(proposal => proposal.PreviewId).ToArray());
        var selected = Assert.Single(stored, proposal => proposal.PreviewId == preview.Id);
        SameCanonicalJson(AgentStoredProposalStatus.Applied, selected.Status);
        SameCanonicalJson(applied.Decisions.Last(decision => decision.Operation == AgentOperation.Apply), selected.Decision);
        var superseded = Assert.Single(stored, proposal => proposal.PreviewId == competitor.Id);
        SameCanonicalJson(AgentStoredProposalStatus.Superseded, superseded.Status);
        Assert.Null(superseded.Decision);
    }

    /// <summary>Rejection exposes the recorded rationale.</summary>
    [Fact]
    public void ReadProposals_AfterReject_MarksRejectedWithRationale()
    {
        using var run = new AgentRunReaderFixture(Deck(101, Card(First)));
        var preview = run.Preview(removes: [Card(First)]);
        const string rationale = "Keep this card.";
        run.Reject(preview.Id, rationale);

        var stored = Assert.Single(Ok(run.CreateReader().ReadProposals(run.RunGuid)));

        SameCanonicalJson(AgentStoredProposalStatus.Rejected, stored.Status);
        SameCanonicalJson(rationale, Assert.IsType<AgentRunDecision>(stored.Decision).Rationale);
    }

    /// <summary>A later Reject preserves the applied status and the original Apply decision.</summary>
    [Fact]
    public void ReadProposals_RejectAfterApply_StaysApplied()
    {
        using var run = new AgentRunReaderFixture(Deck(101, Card(First)));
        var preview = run.Preview(removes: [Card(First)]);
        var applied = run.Apply(preview);
        var rejected = run.TryReject(preview.Id, "Reconsidered.");
        Assert.Equal(AgentOperation.Apply, applied.Decisions[^1].Operation);
        Assert.Equal(AgentErrorCode.ProposalAlreadyDecided, rejected.Error);
        Assert.Single(run.State.Decisions);
        Assert.Equal(applied.Decisions[^1].RevisionId, run.State.Decisions[^1].RevisionId);

        var stored = Assert.Single(Ok(run.CreateReader().ReadProposals(run.RunGuid)));

        SameCanonicalJson(AgentStoredProposalStatus.Applied, stored.Status);
        SameCanonicalJson(applied.Decisions[^1], stored.Decision);
    }

    /// <summary>Retries a transient sharing violation on the preview blob.</summary>
    [Fact]
    public void ReadProposals_PreviewReadFailsOnce_RetriesAndReturnsProposal()
    {
        using var run = new AgentRunReaderFixture(Deck(101, Card(First)));
        var preview = run.Preview(removes: [Card(First)]);
        var previewPath = AgentRunStore.BlobPath(run.RunDirectory, run.State.RevisionPreviews[preview.Id]);
        var previewReads = 0;
        var reader = new AgentRunStoreReader(run.Root, new LocalVolumeProbe(), TimeProvider.System, path =>
        {
            if (path == previewPath && ++previewReads == 1)
            {
                throw new IOException("Sharing violation.", unchecked((int)0x80070020));
            }

            return AgentRunStore.ReadSharedBytes(path);
        }, retryCount: 1, retryDelay: TimeSpan.Zero);

        var stored = Assert.Single(Ok(reader.ReadProposals(run.RunGuid)));

        Assert.Equal(preview.Id, stored.PreviewId);
        Assert.Equal(2, previewReads);
    }

    /// <summary>Uses the injected byte reader to load the preview blob.</summary>
    [Fact]
    public void ReadProposals_InjectedByteReader_ReadsPreviewThroughIt()
    {
        using var run = new AgentRunReaderFixture(Deck(101, Card(First)));
        var preview = run.Preview(removes: [Card(First)]);
        var previewPath = AgentRunStore.BlobPath(run.RunDirectory, run.State.RevisionPreviews[preview.Id]);
        var reads = new List<string>();
        var reader = new AgentRunStoreReader(run.Root, new LocalVolumeProbe(), TimeProvider.System, path =>
        {
            reads.Add(path);
            return AgentRunStore.ReadSharedBytes(path);
        });

        var stored = Assert.Single(Ok(reader.ReadProposals(run.RunGuid)));

        Assert.Equal(preview.Id, stored.PreviewId);
        Assert.Contains(previewPath, reads);
    }

    /// <summary>A sibling applied during projection cannot change the captured state or proposals.</summary>
    [Fact]
    public void ReadRunWithProposals_RunChangesDuringRead_ReturnsStateAndProposalsOfOneCapture()
    {
        using var run = new AgentRunReaderFixture(Deck(101, Card(First), Card(Second)));
        run.Preview(removes: [Card(First)]);
        var sibling = run.Preview(removes: [Card(Second)]);
        var paths = run.State.RevisionPreviews.Values
            .Select(hash => AgentRunStore.BlobPath(run.RunDirectory, hash)).ToHashSet(StringComparer.Ordinal);
        var changed = false;
        var reader = new AgentRunStoreReader(run.Root, new LocalVolumeProbe(), TimeProvider.System, path =>
        {
            if (!changed && paths.Contains(path))
            {
                changed = true;
                run.Apply(sibling);
            }

            return AgentRunStore.ReadSharedBytes(path);
        }, retryCount: 0);

        var state = Ok(reader.ReadRunWithProposals(run.RunGuid, out var proposals));

        Assert.True(changed);
        Assert.Equal(sibling.Candidate.Revision.RevisionId, run.State.CurrentRevisionId);
        Assert.Equal(run.Initial.RevisionId, state.CurrentRevisionId);
        Assert.Equal(2, proposals.Count);
        Assert.All(proposals, proposal => Assert.Equal(AgentStoredProposalStatus.Pending, proposal.Status));
    }

    /// <summary>Corrupt proposal data invalidates the full capture and returns no partial list.</summary>
    [Fact]
    public void ReadRunWithProposals_CorruptProposal_IsUnreadableWithEmptyList()
    {
        using var run = new AgentRunReaderFixture(Deck(101, Card(First), Card(Second)));
        run.Preview(removes: [Card(First)]);
        var corrupt = run.Preview(removes: [Card(Second)]);
        var hash = run.State.RevisionPreviews[corrupt.Id];
        File.WriteAllBytes(AgentRunStore.BlobPath(run.RunDirectory, hash), "invalid preview"u8.ToArray());

        var reader = new AgentRunStoreReader(run.Root, new LocalVolumeProbe(), TimeProvider.System, retryCount: 0);

        var read = reader.ReadRunWithProposals(run.RunGuid, out var proposals);

        Assert.Equal(AgentRunReadStatus.Unreadable, read.Status);
        Assert.Null(read.Value);
        Assert.Empty(proposals);
    }

    /// <summary>Finalizing a run supersedes a pending preview on the current revision.</summary>
    [Fact]
    public void ReadProposals_FinalizedRun_HasNoPending()
    {
        using var run = new AgentRunReaderFixture(Deck(100, Card(First)));
        run.Preview(removes: [Card(First)]);
        var reader = run.CreateReader();
        SameCanonicalJson(AgentStoredProposalStatus.Pending, Assert.Single(Ok(reader.ReadProposals(run.RunGuid))).Status);
        run.Finish();

        var stored = Assert.Single(Ok(reader.ReadProposals(run.RunGuid)));

        SameCanonicalJson(AgentStoredProposalStatus.Superseded, stored.Status);
    }

    /// <summary>A single proposal read matches the corresponding list entry.</summary>
    [Fact]
    public void ReadProposal_StoredPreviewId_ReturnsMatchingProposal()
    {
        using var run = new AgentRunReaderFixture(Deck(101, Card(First)));
        var preview = run.Preview(removes: [Card(First)]);
        var reader = run.CreateReader();

        SameCanonicalJson(Assert.Single(Ok(reader.ReadProposals(run.RunGuid))),
            Ok(reader.ReadProposal(run.RunGuid, preview.Id)));
    }

    /// <summary>Malformed identifiers fail preview identifier validation.</summary>
    [Theory]
    [InlineData("unknown")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void ReadProposal_MalformedId_ReturnsNotFound(string previewId)
    {
        using var run = new AgentRunReaderFixture(Deck(100));

        SameCanonicalJson(AgentRunReadStatus.NotFound, run.CreateReader().ReadProposal(run.RunGuid, previewId).Status);
    }

    /// <summary>A readable run can lack a proposal with a valid identifier.</summary>
    [Fact]
    public void ReadProposal_UnknownIdOnReadableRun_ReturnsNotFound()
    {
        using var run = new AgentRunReaderFixture(Deck(100));

        SameCanonicalJson(AgentRunReadStatus.NotFound, run.CreateReader().ReadProposal(run.RunGuid, new string('f', 64)).Status);
    }

    /// <summary>A corrupt committed state is reported as unreadable.</summary>
    [Fact]
    public void ReadProposal_UnreadableRunState_ReturnsUnreadable()
    {
        using var run = new AgentRunReaderFixture(Deck(101, Card(First)));
        var preview = run.Preview(removes: [Card(First)]);
        File.WriteAllBytes(Path.Combine(run.RunDirectory, "state.json"), "invalid JSON"u8.ToArray());

        AssertProposalReadFailure(run.CreateReader(), run.RunGuid, preview.Id, AgentRunReadStatus.Unreadable);
    }

    /// <summary>Corrupt artifacts on an existing run are reported as unreadable.</summary>
    [Fact]
    public void ReadProposal_CorruptPreviewBlob_ReturnsUnreadable()
    {
        using var run = new AgentRunReaderFixture(Deck(101, Card(First)));
        var preview = run.Preview(removes: [Card(First)]);
        var hash = run.State.RevisionPreviews[preview.Id];
        File.WriteAllBytes(AgentRunStore.BlobPath(run.RunDirectory, hash), "invalid preview"u8.ToArray());

        AssertProposalReadFailure(run.CreateReader(), run.RunGuid, preview.Id, AgentRunReadStatus.Unreadable);
    }

    /// <summary>Missing runs preserve the list status and read metadata.</summary>
    [Fact]
    public void ReadProposal_MissingRunDirectory_ReturnsNotFound()
    {
        using var run = new AgentRunReaderFixture(Deck(100));

        AssertProposalReadFailure(run.CreateReader(), Guid.NewGuid(), new string('f', 64), AgentRunReadStatus.NotFound);
    }

    /// <summary>Rejected roots preserve the list status and read metadata.</summary>
    [Fact]
    public void ReadProposal_RejectedRoot_ReturnsRunRootRejected()
    {
        using var run = new AgentRunReaderFixture(Deck(100));

        AssertProposalReadFailure(run.CreateReader(AgentRunRootVolume.Network), run.RunGuid, new string('f', 64),
            AgentRunReadStatus.RunRootRejected);
    }

    /// <summary>Workflow decisions are visible in the committed reader snapshot.</summary>
    [Fact]
    public void ReadRun_AfterPreviewApplyAndReject_MatchesStoreOpen()
    {
        using var run = new AgentRunReaderFixture(Deck(102, Card(First), Card(Second)));
        run.Apply(run.Preview(removes: [Card(First)]));
        run.Reject(run.Preview(removes: [Card(Second)]).Id, "Keep the second card.");

        SameCanonicalJson(run.State, Ok(run.CreateReader().ReadRun(run.RunGuid)));
    }

    /// <summary>Legacy states can have an initial identifier without a stored deck.</summary>
    [Fact]
    public void ReadRevision_LegacyInitialRevisionWithoutBlob_ReturnsNotFound()
    {
        using var run = new AgentRunReaderFixture(Deck(100));
        var legacyRunId = Guid.NewGuid();
        var initialId = Guid.NewGuid();
        run.SaveLegacy(new AgentRunState
        {
            RunId = legacyRunId,
            RunSpec = new AgentRunSpec { RunId = legacyRunId, InitialDeckHash = "initial-deck" },
            CurrentRevisionId = initialId
        });
        var reader = run.CreateReader();
        Ok(reader.ReadRun(legacyRunId));

        SameCanonicalJson(AgentRunReadStatus.NotFound, reader.ReadRevision(legacyRunId, initialId).Status);
    }

    /// <summary>A missing revision on a readable run is reported as not found.</summary>
    [Fact]
    public void ReadRevision_UnknownRevisionId_ReturnsNotFound()
    {
        using var run = new AgentRunReaderFixture(Deck(100));

        SameCanonicalJson(AgentRunReadStatus.NotFound, run.CreateReader().ReadRevision(run.RunGuid, Guid.NewGuid()).Status);
    }

    /// <summary>Stored history exposes order, parent links, apply rationale and selected ancestry.</summary>
    [Fact]
    public void ReadRevisionHistory_AfterApply_MarksSelectedLineage()
    {
        using var run = new AgentRunReaderFixture(Deck(101, Card(First)));
        var preview = run.Preview(removes: [Card(First)]);
        var applied = run.Apply(preview);
        var candidate = preview.Candidate.Revision;
        var reader = run.CreateReader();

        SameCanonicalJson(candidate, Ok(reader.ReadRevision(run.RunGuid, candidate.RevisionId)));
        var expected = new AgentRunRevisionLineageEntry[]
        {
            new() { RevisionId = run.Initial.RevisionId, CreatedAt = run.Initial.CreatedAt, IsInSelectedLineage = true },
            new()
            {
                RevisionId = candidate.RevisionId,
                ParentRevisionId = preview.Changes.BaseRevisionId,
                CreatedAt = candidate.CreatedAt,
                Rationale = applied.Decisions.Last(decision => decision.Operation == AgentOperation.Apply).Rationale,
                IsInSelectedLineage = true
            }
        };
        var ordered = expected.OrderBy(entry => entry.CreatedAt).ThenBy(entry => entry.RevisionId).ToArray();
        SameCanonicalJson(ordered, Ok(reader.ReadRevisionHistory(run.RunGuid)).ToArray());

        run.Rollback();

        SameCanonicalJson(ordered.Select(entry => entry with
        {
            IsInSelectedLineage = entry.RevisionId == run.Initial.RevisionId
        }).ToArray(), Ok(reader.ReadRevisionHistory(run.RunGuid)).ToArray());
    }

    /// <summary>Revision details include ordered catalog names and the apply decision's evaluation.</summary>
    [Fact]
    public void ReadRevisionDetail_AppliedRevision_ReturnsNamesAndStoredEvaluation()
    {
        using var run = new AgentRunReaderFixture(Deck(102, Card(First), Card(Second), Card(Third)));
        var preview = run.Preview(removes: [Card(Third), Card(Land)]);
        var applied = run.Apply(preview);
        var applyHash = Assert.Single(applied.Decisions.Last(decision => decision.Operation == AgentOperation.Apply).EvidenceHashes);
        var expected = AgentRunStore.LoadRevisionArtifact<AgentRevisionPreview>(run.RunDirectory, applyHash).Evaluation;
        var reader = run.CreateReader();

        var detail = Ok(reader.ReadRevisionDetail(run.RunGuid, applied.CurrentRevisionId));

        SameCanonicalJson(expected, detail.Evaluation);
        SameCanonicalJson(new AgentRunDeckEntry[]
        {
            new() { CardId = First, Name = "Fixture First", Quantity = 1, Zone = AgentZone.MainDeck },
            new() { CardId = Second, Name = "Fixture Second", Quantity = 1, Zone = AgentZone.MainDeck },
            new() { CardId = Land, Name = "Island", Quantity = 97, Zone = AgentZone.MainDeck },
            new() { CardId = AgentRunReaderFixture.Commander, Name = "Fixture Commander", Quantity = 1, Zone = AgentZone.CommandZone }
        }, detail.Decklist.ToArray());
        Assert.Null(Ok(reader.ReadRevisionDetail(run.RunGuid, run.Initial.RevisionId)).Evaluation);
    }

    /// <summary>Preserves the applied decklist and evaluation when the catalog blob is missing.</summary>
    [Fact]
    public void ReadRevisionDetail_UnreadableCatalogBlob_ReturnsDecklistWithReason()
    {
        using var run = new AgentRunReaderFixture(Deck(102, Card(First), Card(Second), Card(Third)));
        var initialState = run.State;
        var catalogHash = Assert.Single(initialState.BlobHashes.Except(initialState.RevisionHashes.Values));
        var preview = run.Preview(removes: [Card(Third), Card(Land)]);
        var applied = run.Apply(preview);
        var applyHash = Assert.Single(applied.Decisions.Last(decision => decision.Operation == AgentOperation.Apply).EvidenceHashes);
        var expected = AgentRunStore.LoadRevisionArtifact<AgentRevisionPreview>(run.RunDirectory, applyHash).Evaluation;
        Assert.NotNull(expected);
        File.Delete(AgentRunStore.BlobPath(run.RunDirectory, catalogHash));
        var reader = run.CreateReader();

        var read = reader.ReadRevisionDetail(run.RunGuid, applied.CurrentRevisionId);

        Assert.Equal("StoreException", read.Detail);
        var detail = Ok(read);
        SameCanonicalJson(expected, detail.Evaluation);
        SameCanonicalJson(new AgentRunDeckEntry[]
        {
            new() { CardId = Land, Quantity = 97, Zone = AgentZone.MainDeck },
            new() { CardId = First, Quantity = 1, Zone = AgentZone.MainDeck },
            new() { CardId = Second, Quantity = 1, Zone = AgentZone.MainDeck },
            new() { CardId = AgentRunReaderFixture.Commander, Quantity = 1, Zone = AgentZone.CommandZone }
        }, detail.Decklist.ToArray());
        Assert.Equal(AgentRunReadStatus.Unreadable, reader.ReadCardNames(run.RunGuid).Status);
    }

    /// <summary>A finish decision's evaluation takes precedence over the applied preview.</summary>
    [Fact]
    public void ReadRevisionDetail_FinishedRun_UsesFinishEvaluation()
    {
        using var run = new AgentRunReaderFixture(Deck(100, Card(First)), AgentMode.Tune,
            goals: [new AgentGoal { Kind = AgentGoalKind.Castability, Unit = AgentGoalUnit.PercentagePoints }]);
        var preview = run.Evaluate(run.Preview(adds: [Card(Second)], removes: [Card(First)]), 40, 60);
        var applied = run.Apply(preview);
        var applyHash = Assert.Single(applied.Decisions.Last(decision => decision.Operation == AgentOperation.Apply).EvidenceHashes);
        var appliedEvaluation = AgentRunStore.LoadRevisionArtifact<AgentRevisionPreview>(run.RunDirectory, applyHash).Evaluation;
        var finalized = run.Finish();
        SameCanonicalJson(applied.CurrentRevisionId, finalized.SelectedRevisionId);
        var finish = run.State.Decisions.Last(decision => decision.Operation == AgentOperation.Finish);
        var finishHash = Assert.Single(finish.EvidenceHashes);
        var expected = AgentRunStore.LoadRevisionArtifact<AgentEvaluationResult>(run.RunDirectory, finishHash);
        Assert.False(string.Equals(appliedEvaluation.Reason, expected.Reason, StringComparison.Ordinal));

        var detail = Ok(run.CreateReader().ReadRevisionDetail(run.RunGuid, finalized.SelectedRevisionId));

        SameCanonicalJson(expected, detail.Evaluation);
    }

    private static T Ok<T>(AgentRunRead<T> read) where T : class
    {
        SameCanonicalJson(AgentRunReadStatus.Ok, read.Status);
        return Assert.IsAssignableFrom<T>(read.Value);
    }

    private static void AssertProposalReadFailure(
        AgentRunStoreReader reader, Guid runId, string previewId, AgentRunReadStatus status)
    {
        var list = reader.ReadProposals(runId);
        var proposal = reader.ReadProposal(runId, previewId);

        SameCanonicalJson(status, list.Status);
        SameCanonicalJson(list.Status, proposal.Status);
        SameCanonicalJson(list.Detail, proposal.Detail);
        SameCanonicalJson(list.ReadAt, proposal.ReadAt);
        Assert.Null(proposal.Value);
    }

    private sealed class LocalVolumeProbe : IAgentRunRootProbe
    {
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }
}
