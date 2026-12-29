using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Core.Tests;

public sealed class AgentWorkbenchValidationTests
{
    [Fact]
    public void PreviewIdRequiresExactly64LowercaseHexCharacters()
    {
        var value = new string('a', 64);
        Assert.True(AgentPreviewId.TryParse(value, out var previewId));
        Assert.Equal(value, previewId.Value);
        Assert.False(AgentPreviewId.TryParse(new string('A', 64), out _));
        Assert.False(AgentPreviewId.TryParse(new string('a', 63), out _));
        Assert.False(AgentPreviewId.TryParse(new string('0', 65), out _));
        Assert.False(AgentPreviewId.TryParse(new string('g', 64), out _));
        Assert.False(AgentPreviewId.TryParse(null, out _));
    }

    [Fact]
    public void RejectValidatesRawRationaleWithoutTrimming()
    {
        Assert.True(AgentPreviewId.TryParse(new string('a', 64), out var previewId));
        var request = new AgentRejectRequest { RunId = Guid.NewGuid(), View = new(previewId, null, Guid.NewGuid()), Rationale = string.Empty };

        Assert.NotNull(request.Validate());
        Assert.NotNull((request with { Rationale = new string(' ', 2048) }).Validate());
        Assert.NotNull((request with { Rationale = " " + new string('x', 2048) }).Validate());

        var valid = request with { Rationale = " " + new string('x', 2046) + "\t" };
        Assert.Null(valid.Validate());
        Assert.Equal(2048, valid.Rationale.Length);
        Assert.StartsWith(" ", valid.Rationale);
        Assert.EndsWith("\t", valid.Rationale);
        Assert.NotNull((valid with { RunId = Guid.Empty }).Validate());
    }

    [Fact]
    public void RejectRequest_ViewWithoutPreviewOrRevision_IsInvalid()
    {
        Assert.True(AgentPreviewId.TryParse(new string('a', 64), out var previewId));
        var request = new AgentRejectRequest
        {
            RunId = Guid.NewGuid(),
            View = new(previewId, null, Guid.NewGuid()),
            Rationale = "Declined."
        };
        Assert.Null(request.Validate());
        Assert.NotNull((request with { View = request.View with { PreviewId = default } }).Validate());
        Assert.NotNull((request with { View = request.View with { CurrentRevisionId = Guid.Empty } }).Validate());
    }

    [Fact]
    public void ObserveRejectsEmptyRunAndRevisionIds()
    {
        var request = Observe(AgentObservationTool.Analysis);

        Assert.Null(request.Validate());
        Assert.NotNull((request with { RunId = Guid.Empty }).Validate());
        Assert.NotNull((request with { RevisionId = Guid.Empty }).Validate());
    }

    [Fact]
    public void EveryToolValidatesRoleAndAgainstArguments()
    {
        foreach (var tool in Enum.GetValues<AgentObservationTool>())
        {
            var request = Observe(tool);
            if (tool == AgentObservationTool.Discover)
            {
                Assert.NotNull(request.Validate());
                Assert.NotNull((request with { Role = " " }).Validate());
                request = request with { Role = "Draw" };
            }
            else
            {
                Assert.NotNull((request with { Role = string.Empty }).Validate());
                Assert.NotNull((request with { Role = "Draw" }).Validate());
            }

            if (tool is AgentObservationTool.Compare or AgentObservationTool.Diff)
            {
                Assert.NotNull(request.Validate());
                Assert.NotNull((request with { AgainstRevisionId = Guid.Empty }).Validate());
                request = request with { AgainstRevisionId = Guid.NewGuid() };
            }
            else
            {
                Assert.NotNull((request with { AgainstRevisionId = Guid.NewGuid() }).Validate());
                Assert.NotNull((request with { AgainstRevisionId = Guid.Empty }).Validate());
            }

            Assert.Null(request.Validate());
            Assert.NotEmpty(tool.ToCliName());
        }
    }

    [Fact]
    public void DiscoverRequiresRoleAndNonemptyIds()
    {
        var request = new AgentDiscoverRequest { RunId = Guid.NewGuid(), RevisionId = Guid.NewGuid(), Role = "Draw" };

        Assert.Null(request.Validate());
        Assert.NotNull((request with { Role = string.Empty }).Validate());
        Assert.NotNull((request with { RunId = Guid.Empty }).Validate());
        Assert.NotNull((request with { RevisionId = Guid.Empty }).Validate());
    }

    [Fact]
    public void RollbackRequiresNonemptyIdsAndOwnerCallerForAuthorization()
    {
        var request = new AgentRollbackRequest
        {
            RunId = Guid.NewGuid(),
            ExpectedCurrentRevisionId = Guid.NewGuid(),
            TargetRevisionId = Guid.NewGuid()
        };
        var authorized = request with
        {
            Authorization = new AgentRollbackAuthorization
            {
                AuthorizedBy = AgentAuthority.User,
                RunId = request.RunId,
                TargetRevisionId = request.TargetRevisionId
            }
        };

        Assert.Null(request.Validate(AgentWorkbenchCaller.Model));
        Assert.Null(authorized.Validate(AgentWorkbenchCaller.Owner));
        Assert.NotNull(authorized.Validate(AgentWorkbenchCaller.Model));
        Assert.NotNull((request with { RunId = Guid.Empty }).Validate(AgentWorkbenchCaller.Owner));
        Assert.NotNull((request with { ExpectedCurrentRevisionId = Guid.Empty }).Validate(AgentWorkbenchCaller.Owner));
        Assert.NotNull((request with { TargetRevisionId = Guid.Empty }).Validate(AgentWorkbenchCaller.Owner));
    }

    [Fact]
    public void PreviewRejectsAddsInRemovalsOnlyRunsAndValidatesIds()
    {
        var request = new AgentPreviewRequest
        {
            RunId = Guid.NewGuid(),
            ChangeSet = new AgentRevisionChangeSet
            {
                BaseRevisionId = Guid.NewGuid(),
                Adds = [new AgentCardQuantity { CardId = Guid.NewGuid(), Quantity = 1 }]
            }
        };

        Assert.Null(request.Validate(removalsOnly: false));
        Assert.NotNull(request.Validate(removalsOnly: true));
        Assert.NotNull((request with { RunId = Guid.Empty }).Validate(removalsOnly: false));
        Assert.NotNull((request with { ChangeSet = request.ChangeSet with { BaseRevisionId = Guid.Empty } })
            .Validate(removalsOnly: false));
        Assert.NotNull((request with { Rationale = new string('x', 2049) }).Validate(removalsOnly: false));
    }

    private static AgentObserveRequest Observe(AgentObservationTool tool) => new()
    {
        RunId = Guid.NewGuid(),
        RevisionId = Guid.NewGuid(),
        Tool = tool
    };
}
