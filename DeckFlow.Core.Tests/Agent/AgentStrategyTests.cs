using DeckFlow.Core.Agent;
using DeckFlow.Core.Manabase;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Exercises sealed card intent, inferred revisions, and raw castability labels.</summary>
public sealed class AgentStrategyTests
{
    private static readonly DateTimeOffset StoreStartedAt = new(2026, 12, 12, 18, 0, 0, TimeSpan.Zero);

    /// <summary>Preserves every role and isolates the sealed model from caller mutations.</summary>
    [Fact]
    public void Intent_MultipleRoles_PreservesAll()
    {
        var cardId = Guid.NewGuid();
        var roles = new[] { "combo resource", "mana source", "sacrifice outlet" };
        var model = CreateModel(new AgentCardIntent { CardId = cardId, Roles = roles });

        roles[0] = "changed";

        var intent = Assert.Single(model.GetCardIntents(Guid.NewGuid()));
        Assert.Equal(cardId, intent.CardId);
        Assert.Equal<string>(["combo resource", "mana source", "sacrifice outlet"], intent.Roles);
    }

    /// <summary>Excludes a shuffle-only titan and still evaluates the other candidates.</summary>
    [Fact]
    public void Intent_NeverCast_ShuffleTitanNotCastTarget()
    {
        var titan = new AgentCardIntent
        {
            CardId = Guid.NewGuid(),
            Roles = ["shuffle trigger"],
            IntendedUse = "Shuffle the graveyard into the library",
            CastIntent = AgentCastIntent.Never,
        };
        var otherCardId = Guid.NewGuid();
        var calls = new List<Guid>();

        var result = CreateModel(titan).AssessCastability(Guid.NewGuid(), [titan.CardId, otherCardId], cardId =>
        {
            calls.Add(cardId);
            return RawCastability();
        });

        Assert.Equal(otherCardId, Assert.Single(calls));
        var target = Assert.Single(result.Targets);
        Assert.Equal(otherCardId, target.CardId);
        Assert.Equal(AgentCastIntent.Unknown, target.CastIntent);
        Assert.True(result.HasIntentLimitation);
    }

    /// <summary>Keeps a shuffle-only inference after a deck apply without creating another intent revision.</summary>
    [Fact]
    public void Intent_InferredNeverCast_CarriesForwardAcrossDeckRevisions()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("D"));
        try
        {
            var firstDeck = CreateDeck();
            var nextDeck = CreateDeck() with { BaseRevisionId = firstDeck.RevisionId };
            var titan = new AgentCardIntent
            {
                CardId = Guid.NewGuid(),
                Roles = ["shuffle trigger"],
                CastIntent = AgentCastIntent.Never,
                Authority = AgentAuthority.Model,
                Confidence = 1m,
            };
            var (store, runId) = CreateStore(root, firstDeck, [], acceptedRevisions: 1);
            var inferred = CreateRevision(firstDeck, titan);
            Assert.Null(store.ReviseIntent(runId, inferred).Error);
            Assert.Null(store.Apply(runId, firstDeck.RevisionId, nextDeck).Error);

            var outdated = CreateRevision(firstDeck, titan with { CastIntent = AgentCastIntent.Normal }) with
            {
                BaseRevisionId = inferred.RevisionId,
            };
            Assert.Equal(AgentErrorCode.RevisionNotFound, store.ReviseIntent(runId, outdated).Error);

            var state = Assert.IsType<AgentRunState>(store.Open(runId).Value);
            Assert.Equal(nextDeck.RevisionId, state.CurrentRevisionId);
            var model = state.GetIntentModel();
            var carried = Assert.Single(model.Revisions);
            Assert.Equal(inferred.RevisionId, carried.RevisionId);
            Assert.Equal(firstDeck.RevisionId, carried.DeckRevisionId);
            var intent = Assert.Single(model.GetCardIntents(nextDeck.RevisionId));
            Assert.Equal(AgentCastIntent.Never, intent.CastIntent);

            var assessment = model.AssessCastability(nextDeck.RevisionId, [titan.CardId],
                _ => throw new InvalidOperationException("Never-cast cards should not be assessed."));
            Assert.Empty(assessment.Targets);
            Assert.True(assessment.HasIntentLimitation);
            Assert.Equal(titan.CardId, Assert.Single(assessment.ExcludedNeverCastCardIds));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>Rejects a mixed revision that includes an override of a sealed intent.</summary>
    [Fact]
    public void Revise_UserConfirmedIntent_Immutable()
    {
        var deck = CreateDeck();
        var userIntent = new AgentCardIntent
        {
            CardId = Guid.NewGuid(),
            Roles = ["combo resource"],
            CastIntent = AgentCastIntent.Normal,
            Required = true,
        };
        var model = CreateModel(userIntent);
        var inferred = new AgentCardIntent { CardId = Guid.NewGuid(), Authority = AgentAuthority.Model };
        var first = CreateRevision(deck, inferred);
        var revised = Assert.IsType<AgentIntentModel>(model.Revise(deck, first).Value);

        var rejected = revised.Revise(deck, CreateRevision(deck, inferred with { Roles = ["changed"] },
            userIntent with { Authority = AgentAuthority.Model, Roles = [], CastIntent = AgentCastIntent.Never })
            with
        { BaseRevisionId = first.RevisionId });

        Assert.Equal(AgentErrorCode.UserConfirmedIntentImmutable, rejected.Error);
        Assert.Null(rejected.Value);
        Assert.Equal(first.RevisionId, Assert.Single(revised.Revisions).RevisionId);
        var current = revised.GetCardIntents(deck.RevisionId);
        Assert.Equal(2, current.Count);
        var sealedIntent = Assert.Single(current, intent => intent.CardId == userIntent.CardId);
        Assert.Equal<string>(userIntent.Roles, sealedIntent.Roles);
        Assert.Equal(AgentAuthority.User, sealedIntent.Authority);
        Assert.True(sealedIntent.Required);
        Assert.Equal(AgentCastIntent.Normal, sealedIntent.CastIntent);
        Assert.Empty(Assert.Single(current, intent => intent.CardId == inferred.CardId).Roles);
    }

    /// <summary>Labels a conditional target or a target cast from an explicit non-hand zone.</summary>
    [Theory]
    [InlineData(AgentCastIntent.Conditional, AgentZone.MainDeck, true)]
    [InlineData(AgentCastIntent.Normal, AgentZone.CommandZone, true)]
    [InlineData(AgentCastIntent.Normal, AgentZone.MainDeck, false)]
    [InlineData(AgentCastIntent.Unknown, null, false)]
    public void Assess_UnadjustedManabase_LabelsLimitation(AgentCastIntent castIntent, AgentZone? zone, bool limited)
    {
        var cardId = Guid.NewGuid();
        var raw = RawCastability();
        var result = CreateModel(new AgentCardIntent { CardId = cardId, CastIntent = castIntent, IntendedZone = zone })
            .AssessCastability(Guid.NewGuid(), [cardId], _ => raw);

        Assert.Equal(AgentCastabilityBasis.Unadjusted, result.Basis);
        Assert.Equal(limited, result.HasIntentLimitation);
        var target = Assert.Single(result.Targets);
        Assert.Equal(cardId, target.CardId);
        Assert.Equal(castIntent, target.CastIntent);
        Assert.Same(raw, target.RawCastability);
    }

    /// <summary>Requires a meaningful reason and an evidence ID before accepting inferred intent.</summary>
    [Theory]
    [InlineData("  ", true)]
    [InlineData("Observed a combo line", false)]
    public void Revise_MissingReasonOrEvidence_Rejects(string reason, bool hasEvidence)
    {
        var deck = CreateDeck();
        var model = new AgentIntentModel(new AgentRunSpec());
        var revision = CreateRevision(deck) with
        {
            Reason = reason,
            EvidenceIds = hasEvidence ? [Guid.NewGuid()] : [],
        };

        Assert.Equal(AgentErrorCode.InvalidRunInput, model.Revise(deck, revision).Error);
        Assert.Empty(model.Revisions);
    }

    /// <summary>Limits the flag and exclusion list to cards included in the assessment.</summary>
    [Fact]
    public void Assess_LimitationFlag_ScopedToCandidates()
    {
        var deck = CreateDeck();
        var titan = new AgentCardIntent { CardId = Guid.NewGuid(), CastIntent = AgentCastIntent.Never };
        var model = CreateModel(titan);
        var otherCardId = Guid.NewGuid();

        var withoutTitan = model.AssessCastability(deck.RevisionId, [otherCardId], _ => RawCastability());
        Assert.False(withoutTitan.HasIntentLimitation);
        Assert.Empty(withoutTitan.ExcludedNeverCastCardIds);
        Assert.Equal(otherCardId, Assert.Single(withoutTitan.Targets).CardId);

        var withTitan = model.AssessCastability(deck.RevisionId, [titan.CardId, otherCardId, titan.CardId],
            _ => RawCastability());
        Assert.True(withTitan.HasIntentLimitation);
        Assert.Equal(titan.CardId, Assert.Single(withTitan.ExcludedNeverCastCardIds));
        Assert.Equal(otherCardId, Assert.Single(withTitan.Targets).CardId);
    }

    /// <summary>Rejects an inferred intent that claims user authority.</summary>
    [Fact]
    public void Revise_InferredIntentClaimingUserAuthority_Rejected()
    {
        var deck = CreateDeck();
        var model = new AgentIntentModel(new AgentRunSpec());
        var intent = new AgentCardIntent { CardId = Guid.NewGuid(), Authority = AgentAuthority.User };

        var result = model.Revise(deck, CreateRevision(deck, intent));

        Assert.Equal(AgentErrorCode.InvalidRunInput, result.Error);
        Assert.Null(result.Value);
        Assert.Empty(model.Revisions);
    }

    /// <summary>Rejects a revision ID already in the history even when the deck and base match.</summary>
    [Fact]
    public void Revise_DuplicateRevisionId_Rejected()
    {
        var deck = CreateDeck();
        var model = new AgentIntentModel(new AgentRunSpec());
        var intent = new AgentCardIntent { CardId = Guid.NewGuid(), Authority = AgentAuthority.Model, Confidence = 0m };
        var first = CreateRevision(deck, intent);
        var revised = Assert.IsType<AgentIntentModel>(model.Revise(deck, first).Value);
        var duplicate = first with { BaseRevisionId = first.RevisionId };

        var result = revised.Revise(deck, duplicate);

        Assert.Equal(AgentErrorCode.InvalidRunInput, result.Error);
        Assert.Null(result.Value);
        Assert.Equal(first.RevisionId, Assert.Single(revised.Revisions).RevisionId);
    }

    /// <summary>Rejects an evidence list that contains only empty identifiers.</summary>
    [Fact]
    public void Revise_AllEmptyEvidenceIds_Rejected()
    {
        var deck = CreateDeck();
        var model = new AgentIntentModel(new AgentRunSpec());
        var revision = CreateRevision(deck) with { EvidenceIds = [Guid.Empty, Guid.Empty] };

        var result = model.Revise(deck, revision);

        Assert.Equal(AgentErrorCode.InvalidRunInput, result.Error);
        Assert.Null(result.Value);
        Assert.Empty(model.Revisions);
    }

    /// <summary>Returns typed errors for null inferred collections without updating the model or store.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Revise_NullIntentMembers_TypedErrorNoThrow(bool rolesAreNull)
    {
        var deck = CreateDeck();
        var model = new AgentIntentModel(new AgentRunSpec());
        var intent = new AgentCardIntent { CardId = Guid.NewGuid(), Authority = AgentAuthority.Model };
        intent = rolesAreNull ? intent with { Roles = null! } : intent with { EvidenceIds = null! };
        var revision = CreateRevision(deck, intent);

        var modelResult = model.Revise(deck, revision);
        Assert.Equal(AgentErrorCode.InvalidRunInput, modelResult.Error);
        Assert.Null(modelResult.Value);
        Assert.Empty(model.Revisions);

        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("D"));
        try
        {
            var (_, runId) = CreateStore(root, deck, []);
            var store = new AgentRunStore(root, new LocalVolumeProbe(),
                new FixedClock(StoreStartedAt.AddSeconds(1)));
            var before = Assert.IsType<AgentRunState>(store.Open(runId).Value);

            var storeResult = store.ReviseIntent(runId, revision);

            Assert.Equal(AgentErrorCode.InvalidRunInput, storeResult.Error);
            Assert.Null(storeResult.Value);
            var after = Assert.IsType<AgentRunState>(store.Open(runId).Value);
            Assert.Empty(after.IntentRevisions);
            Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>Rejects unknown authority and confidence on either side of the allowed range.</summary>
    [Theory]
    [InlineData(AgentAuthority.Unknown, null)]
    [InlineData(AgentAuthority.Model, -1)]
    [InlineData(AgentAuthority.Model, 101)]
    public void Revise_InferredIntentUnknownAuthorityOrConfidenceOutOfRange_Rejected(
        AgentAuthority authority,
        int? confidencePercent)
    {
        var deck = CreateDeck();
        var model = new AgentIntentModel(new AgentRunSpec());
        var intent = new AgentCardIntent
        {
            CardId = Guid.NewGuid(),
            Authority = authority,
            Confidence = confidencePercent / 100m,
        };

        var result = model.Revise(deck, CreateRevision(deck, intent));

        Assert.Equal(AgentErrorCode.InvalidRunInput, result.Error);
        Assert.Null(result.Value);
        Assert.Empty(model.Revisions);
    }

    /// <summary>Validates deck and base links while resolving the latest inferred snapshot.</summary>
    [Fact]
    public void Revise_RequiresLinkedDeckAndCurrentBase()
    {
        var firstDeck = CreateDeck();
        var nextDeck = CreateDeck();
        var roles = new[] { "combo resource" };
        var intent = new AgentCardIntent { CardId = Guid.NewGuid(), Roles = roles, Authority = AgentAuthority.Model };
        var first = CreateRevision(firstDeck, intent);
        var next = CreateRevision(nextDeck, intent with { Roles = ["interaction"] });
        var model = new AgentIntentModel(new AgentRunSpec());

        Assert.Equal(AgentErrorCode.RevisionNotFound, model.Revise(nextDeck, first).Error);
        var afterFirst = Assert.IsType<AgentIntentModel>(model.Revise(firstDeck, first).Value);
        roles[0] = "changed";
        Assert.Equal(AgentErrorCode.StaleRevision, afterFirst.Revise(nextDeck, next).Error);
        var afterNext = Assert.IsType<AgentIntentModel>(afterFirst.Revise(nextDeck,
            next with { BaseRevisionId = first.RevisionId }).Value);

        Assert.Empty(model.Revisions);
        Assert.Equal(first.RevisionId, Assert.Single(afterFirst.Revisions).RevisionId);
        Assert.Equal(first.RevisionId, afterNext.Revisions[1].BaseRevisionId);
        Assert.Equal(nextDeck.RevisionId, afterNext.Revisions[1].DeckRevisionId);
        var firstIntent = Assert.Single(afterFirst.GetCardIntents(firstDeck.RevisionId));
        Assert.Equal("combo resource", Assert.Single(firstIntent.Roles));
        var latestIntent = Assert.Single(afterNext.GetCardIntents(firstDeck.RevisionId));
        Assert.Equal("interaction", Assert.Single(latestIntent.Roles));
    }

    /// <summary>Reopens persisted intent history and verifies that a rejected revision left the store unchanged.</summary>
    [Fact]
    public void Revise_StorePersistsAndRejectsAtomically()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("D"));
        try
        {
            var deck = CreateDeck();
            var userIntent = new AgentCardIntent { CardId = Guid.NewGuid(), Authority = AgentAuthority.User };
            var (store, key) = CreateStore(root, deck, [userIntent]);
            var inferred = new AgentCardIntent
            {
                CardId = Guid.NewGuid(),
                CastIntent = AgentCastIntent.Conditional,
                Authority = AgentAuthority.Model,
            };
            var first = CreateRevision(deck, inferred);
            Assert.Null(store.ReviseIntent(key, first).Error);

            var reopenedStore = new AgentRunStore(root, new LocalVolumeProbe(),
                new FixedClock(StoreStartedAt.AddSeconds(1)));
            var before = Assert.IsType<AgentRunState>(reopenedStore.Open(key).Value);
            Assert.Equal(first.RevisionId, Assert.Single(before.GetIntentModel().Revisions).RevisionId);
            Assert.Equal(AgentErrorCode.UserConfirmedIntentImmutable, reopenedStore.ReviseIntent(key,
                CreateRevision(deck, userIntent with { Authority = AgentAuthority.Model, Roles = ["replacement"] })
                with
                { BaseRevisionId = first.RevisionId }).Error);

            var after = Assert.IsType<AgentRunState>(reopenedStore.Open(key).Value);
            Assert.Equal(first.RevisionId, Assert.Single(after.IntentRevisions).RevisionId);
            Assert.Equal(before.UpdatedAt, after.UpdatedAt);
            var intents = after.GetIntentModel().GetCardIntents(deck.RevisionId);
            Assert.Equal(AgentCastIntent.Conditional, Assert.Single(intents, intent => intent.CardId == inferred.CardId).CastIntent);
            Assert.Empty(Assert.Single(intents, intent => intent.CardId == userIntent.CardId).Roles);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static (AgentRunStore Store, string RunId) CreateStore(
        string root,
        AgentDeckRevision deck,
        IReadOnlyList<AgentCardIntent> userIntents,
        int acceptedRevisions = 0)
    {
        var runId = Guid.NewGuid();
        var duration = TimeSpan.FromMinutes(5);
        var spec = new AgentRunSpec
        {
            RunId = runId,
            InitialDeckHash = deck.DeckHash,
            CardIntents = userIntents,
            Authorization = new AgentRunAuthorization
            {
                AuthorizedBy = AgentAuthority.User,
                RunFamilyId = runId,
                InputHash = deck.DeckHash,
                Budget = new AgentBudgetSeal
                {
                    Limits = new AgentBudget { Duration = duration, AcceptedRevisions = acceptedRevisions },
                    StartedAt = StoreStartedAt,
                    Deadline = StoreStartedAt + duration,
                },
            },
        };
        var store = new AgentRunStore(root, new LocalVolumeProbe(), new FixedClock(StoreStartedAt));
        Assert.Null(store.Create(spec, deck).Error);
        return (store, runId.ToString("D"));
    }

    private static AgentIntentModel CreateModel(AgentCardIntent intent) =>
        new(new AgentRunSpec { CardIntents = [intent with { Authority = AgentAuthority.User }] });

    private static AgentDeckRevision CreateDeck() => new()
    {
        RevisionId = Guid.NewGuid(),
        DeckHash = "test-deck",
    };

    private static AgentIntentRevision CreateRevision(AgentDeckRevision deck, params AgentCardIntent[] intents) => new()
    {
        RevisionId = Guid.NewGuid(),
        DeckRevisionId = deck.RevisionId,
        InferredIntents = intents,
        Reason = "Observed a combo line",
        EvidenceIds = [Guid.NewGuid()],
    };

    private static CardCastability RawCastability() => new()
    {
        Name = "Spell",
        ManaValue = 3,
        OnCurveTurn = 3,
        CastPercent = 73,
        LimitingFactor = "color",
    };

    private sealed class LocalVolumeProbe : IAgentRunRootProbe
    {
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
