using DeckFlow.Core.CutLab;
using DeckFlow.Web.Models.Api;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Tests for <see cref="CutLabDecisionApplier"/> covering shared immutable decision application rules.</summary>
public sealed class CutLabDecisionApplierTests
{
    [Fact]
    public void Apply_Accept_AppendsAcceptedDecisionWithoutMutatingPool()
    {
        CutLabState state = BuildState();

        CutLabState updated = CutLabDecisionApplier.Apply(state, "Arcane Signet", CutLabDecideAction.Accept, "round-1");

        CutLabDecision decision = Assert.Single(updated.Decisions);
        Assert.Equal("Arcane Signet", decision.CardName);
        Assert.Equal(CutLabDecisionKind.Accepted, decision.Kind);
        Assert.Equal("round-1", decision.Round);
        Assert.Equal(1, decision.Ordinal);
        Assert.Same(state.Pool, updated.Pool);
        Assert.DoesNotContain(CutLabWorkingList.Derive(updated.Pool, updated.Decisions), card => card.Name == "Arcane Signet");
    }

    [Fact]
    public void Apply_AcceptWithThemeAvailability_PersistsFlagThroughStateJson()
    {
        CutLabState state = BuildState();

        CutLabState updated = CutLabDecisionApplier.Apply(state, "Arcane Signet", CutLabDecideAction.Accept, "round-1", checkedCommanderThemesAvailable: true);
        CutLabState restored = CutLabStateSerializer.Deserialize(CutLabStateSerializer.Serialize(updated));

        Assert.True(Assert.Single(restored.Decisions).CheckedCommanderThemesAvailable);
    }

    [Fact]
    public void Apply_Accept_OvershootingCard_ReturnsStateUnchanged()
    {
        CutLabState state = BuildStateWithQuantities(cardQuantity: 3, remainingCardsToCut: 1);

        CutLabState updated = CutLabDecisionApplier.Apply(state, "Arcane Signet", CutLabDecideAction.Accept, "round-1");

        Assert.Same(state, updated);
        Assert.Empty(updated.Decisions);
    }

    [Fact]
    public void Apply_Accept_FittingCard_AppendsAcceptedDecision()
    {
        CutLabState state = BuildStateWithQuantities(cardQuantity: 1, remainingCardsToCut: 1);

        CutLabState updated = CutLabDecisionApplier.Apply(state, "Arcane Signet", CutLabDecideAction.Accept, "round-1");

        CutLabDecision decision = Assert.Single(updated.Decisions);
        Assert.Equal("Arcane Signet", decision.CardName);
        Assert.Equal(CutLabDecisionKind.Accepted, decision.Kind);
    }

    [Fact]
    public void Apply_Accept_AddedBasicAdjustmentCountsTowardOvershootBudget()
    {
        CutLabState state = BuildStateWithQuantities(cardQuantity: 1, remainingCardsToCut: 0) with
        {
            QuantityAdjustments =
            [
                new CutLabQuantityAdjustment
                {
                    Name = "Island",
                    Delta = 1,
                    IsAddedBasic = true,
                },
            ],
        };

        CutLabState updated = CutLabDecisionApplier.Apply(state, "Arcane Signet", CutLabDecideAction.Accept, "round-1");

        CutLabDecision decision = Assert.Single(updated.Decisions);
        Assert.Equal("Arcane Signet", decision.CardName);
        Assert.Equal(CutLabDecisionKind.Accepted, decision.Kind);
    }

    [Theory]
    [InlineData(CutLabDecideAction.Reject, CutLabDecisionKind.Rejected)]
    [InlineData(CutLabDecideAction.Defer, CutLabDecisionKind.Deferred)]
    public void Apply_RejectOrDefer_AppendsDecisionAndLeavesCardInWorkingList(
        CutLabDecideAction action,
        CutLabDecisionKind expectedKind)
    {
        CutLabState state = BuildState();

        CutLabState updated = CutLabDecisionApplier.Apply(state, "Arcane Signet", action, "round-2");

        CutLabDecision decision = Assert.Single(updated.Decisions);
        Assert.Equal(expectedKind, decision.Kind);
        Assert.Same(state.Pool, updated.Pool);
        Assert.Contains(CutLabWorkingList.Derive(updated.Pool, updated.Decisions), card => card.Name == "Arcane Signet");
    }

    [Fact]
    public void Apply_Restore_RemovesAllDecisionRecordsForCardAndReturnsOriginalPoolEntry()
    {
        CutLabState state = BuildState(
            new CutLabDecision
            {
                CardName = "Arcane Signet",
                Kind = CutLabDecisionKind.Deferred,
                Round = "round-2",
                Ordinal = 1,
            },
            new CutLabDecision
            {
                CardName = "Arcane Signet",
                Kind = CutLabDecisionKind.Rejected,
                Round = "round-3",
                Ordinal = 2,
            },
            new CutLabDecision
            {
                CardName = "Arcane Signet",
                Kind = CutLabDecisionKind.Accepted,
                Round = "round-1",
                Ordinal = 3,
            },
            new CutLabDecision
            {
                CardName = "Other Card",
                Kind = CutLabDecisionKind.Accepted,
                Round = "round-1",
                Ordinal = 4,
            });

        CutLabState updated = CutLabDecisionApplier.Apply(state, "Arcane Signet", CutLabDecideAction.Restore, "round-3");

        Assert.DoesNotContain(updated.Decisions, decision => string.Equals(decision.CardName, "Arcane Signet", StringComparison.OrdinalIgnoreCase));
        Assert.Single(updated.Decisions);
        CutLabPoolCard restored = Assert.Single(CutLabWorkingList.Derive(updated.Pool, updated.Decisions), card => card.Name == "Arcane Signet");
        Assert.Equal("Artifact", restored.TypeLine);
        Assert.Equal("pkg-1", restored.PackageId);
    }

    [Theory]
    [InlineData(CutLabDecisionKind.Rejected)]
    [InlineData(CutLabDecisionKind.Deferred)]
    public void Apply_UndoSoftKeep_RemovesOnlyLatestDecision(CutLabDecisionKind latestKind)
    {
        CutLabState state = BuildState(
            new CutLabDecision { CardName = "Arcane Signet", Kind = CutLabDecisionKind.Deferred, Round = "round-1", Ordinal = 1 },
            new CutLabDecision { CardName = "Arcane Signet", Kind = latestKind, Round = "round-2", Ordinal = 2 });

        CutLabState updated = CutLabDecisionApplier.Apply(state, "Arcane Signet", CutLabDecideAction.Undo, "round-2");

        CutLabDecision remaining = Assert.Single(updated.Decisions);
        Assert.Equal(CutLabDecisionKind.Deferred, remaining.Kind);
        Assert.Equal(1, remaining.Ordinal);
    }

    [Theory]
    [InlineData(CutLabDecisionKind.Accepted)]
    [InlineData(null)]
    public void Apply_UndoWithoutLatestSoftKeep_LeavesStateUnchanged(CutLabDecisionKind? latestKind)
    {
        CutLabState state = latestKind is null
            ? BuildState()
            : BuildState(new CutLabDecision { CardName = "Arcane Signet", Kind = latestKind.Value, Round = "round-1", Ordinal = 1 });

        CutLabState updated = CutLabDecisionApplier.Apply(state, "Arcane Signet", CutLabDecideAction.Undo, "round-1");

        Assert.Same(state, updated);
    }

    [Fact]
    public void Apply_UndoLockedCard_AllowsUndoAndRejectDoesNotLockCard()
    {
        CutLabState state = BuildState(new CutLabDecision { CardName = "Arcane Signet", Kind = CutLabDecisionKind.Rejected, Round = "round-1", Ordinal = 1 }) with
        {
            Pool = BuildState().Pool.Select(card => card.Name == "Arcane Signet" ? card with { IsLocked = true } : card).ToArray(),
        };

        CutLabState updated = CutLabDecisionApplier.Apply(state, "Arcane Signet", CutLabDecideAction.Undo, "round-1");
        CutLabState rejected = CutLabDecisionApplier.Apply(BuildState(), "Arcane Signet", CutLabDecideAction.Reject, "round-1");

        Assert.Empty(updated.Decisions);
        Assert.False(Assert.Single(rejected.Pool, card => card.Name == "Arcane Signet").IsLocked);
    }

    [Fact]
    public void Apply_AcceptLockedCommander_DoesNotCutCommanderAndPreservesCommanderLock()
    {
        CutLabState state = BuildState();

        CutLabState updated = CutLabDecisionApplier.Apply(state, "Commander", CutLabDecideAction.Accept, "round-1");

        Assert.Empty(updated.Decisions);
        CutLabPoolCard commander = Assert.Single(updated.Pool, card => card.Name == "Commander");
        Assert.True(commander.IsCommander);
        Assert.True(commander.IsLocked);
        Assert.Contains(CutLabWorkingList.Derive(updated.Pool, updated.Decisions), card => card.Name == "Commander");
    }

    [Fact]
    public void Apply_MultipleDecisions_AssignsStrictlyIncreasingOrdinals()
    {
        CutLabState state = BuildState();

        CutLabState deferred = CutLabDecisionApplier.Apply(state, "Arcane Signet", CutLabDecideAction.Defer, "round-2");
        CutLabState rejected = CutLabDecisionApplier.Apply(deferred, "Counterspell", CutLabDecideAction.Reject, "round-3");
        CutLabState accepted = CutLabDecisionApplier.Apply(rejected, "Lightning Greaves", CutLabDecideAction.Accept, "round-1");

        Assert.Equal([1, 2, 3], accepted.Decisions.Select(decision => decision.Ordinal).ToArray());
    }

    [Fact]
    public void LatestRoundForCard_UsesHighestOrdinalRoundAndFallsBackToRound1()
    {
        CutLabState state = BuildState(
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
                Ordinal = 4,
            },
            new CutLabDecision
            {
                CardName = "Counterspell",
                Kind = CutLabDecisionKind.Accepted,
                Round = CutLabCutRoundEngine.Round1Key,
                Ordinal = 3,
            });

        Assert.Equal(CutLabCutRoundEngine.Round3Key, CutLabDecisionApplier.LatestRoundForCard(state, "Arcane Signet"));
        Assert.Equal(CutLabCutRoundEngine.Round1Key, CutLabDecisionApplier.LatestRoundForCard(state, "Lightning Greaves"));
    }

    [Fact]
    public void RestartRounds_RemovesOnlyRejectedAndDeferredDecisionsFromAllFourRounds()
    {
        CutLabState state = BuildState(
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
            new CutLabDecision
            {
                CardName = "Other Accepted",
                Kind = CutLabDecisionKind.Accepted,
                Round = CutLabCutRoundEngine.Round2Key,
                Ordinal = 8,
            });

        CutLabState updated = CutLabDecisionApplier.RestartRounds(state);

        Assert.DoesNotContain(updated.Decisions, decision => decision.CardName == "Round 1 Rejected");
        Assert.DoesNotContain(updated.Decisions, decision => decision.CardName == "Round 2 Deferred");
        Assert.Contains(updated.Decisions, decision => decision.CardName == "Round 1 Accepted" && decision.Kind == CutLabDecisionKind.Accepted);
        Assert.DoesNotContain(updated.Decisions, decision => decision.CardName == "Round 3 Rejected");
        Assert.Contains(updated.Decisions, decision => decision.CardName == "Second Pass Deferred" && decision.Round == CutLabCutRoundEngine.SecondPassDeferredKey);
        Assert.DoesNotContain(updated.Decisions, decision => decision.CardName == "Second Pass Rejected" && decision.Round == CutLabCutRoundEngine.SecondPassRejectedKey);
        Assert.Contains(updated.Decisions, decision => decision.CardName == "Whatif Deferred" && decision.Round == CutLabCutRoundEngine.WhatifSwapKey);
        Assert.Contains(updated.Decisions, decision => decision.CardName == "Other Accepted" && decision.Kind == CutLabDecisionKind.Accepted);
    }

    [Theory]
    [InlineData(CutLabCutRoundEngine.Round1Key)]
    [InlineData(CutLabCutRoundEngine.SecondPassDeferredKey)]
    [InlineData(CutLabCutRoundEngine.SecondPassRejectedKey)]
    public void RestartRounds_UppercaseRejectedRoundKey_ClearsDecision(string round)
    {
        CutLabState state = BuildState(
            new CutLabDecision
            {
                CardName = "Rejected Card",
                Kind = CutLabDecisionKind.Rejected,
                Round = round.ToUpperInvariant(),
                Ordinal = 1,
            });

        CutLabState updated = CutLabDecisionApplier.RestartRounds(state);

        Assert.Empty(updated.Decisions);
    }

    [Fact]
    public void RestartRounds_UppercaseDeferredRoundKey_ClearsDecision()
    {
        CutLabState state = BuildState(
            new CutLabDecision
            {
                CardName = "Deferred Card",
                Kind = CutLabDecisionKind.Deferred,
                Round = CutLabCutRoundEngine.Round2Key.ToUpperInvariant(),
                Ordinal = 1,
            });

        CutLabState updated = CutLabDecisionApplier.RestartRounds(state);

        Assert.Empty(updated.Decisions);
    }

    private static CutLabState BuildState(params CutLabDecision[] decisions)
        => new()
        {
            Commander = "Commander",
            Pool =
            [
                new CutLabPoolCard
                {
                    Name = "Commander",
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
                    PackageId = "pkg-1",
                },
                new CutLabPoolCard
                {
                    Name = "Counterspell",
                    Quantity = 99,
                    TypeLine = "Instant",
                },
                new CutLabPoolCard
                {
                    Name = "Lightning Greaves",
                    Quantity = 1,
                    TypeLine = "Artifact",
                },
            ],
            Decisions = decisions,
        };

    private static CutLabState BuildStateWithQuantities(int cardQuantity, int remainingCardsToCut)
    {
        int fillerQuantity = 99 + remainingCardsToCut - cardQuantity;
        CutLabPoolCard[] pool =
        [
            new CutLabPoolCard
            {
                Name = "Commander",
                Quantity = 1,
                TypeLine = "Legendary Creature",
                IsCommander = true,
                IsLocked = true,
            },
            new CutLabPoolCard
            {
                Name = "Arcane Signet",
                Quantity = cardQuantity,
                TypeLine = "Artifact",
                PackageId = "pkg-1",
            },
            new CutLabPoolCard
            {
                Name = "Filler Card",
                Quantity = fillerQuantity,
                TypeLine = "Instant",
            },
        ];

        return new CutLabState
        {
            Commander = "Commander",
            Pool = pool,
            Decisions = [],
        };
    }
}
