using DeckFlow.Core.Agent;
using DeckFlow.Core.Manabase;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Exercises sealed card intent, inferred revisions, and raw castability labels.</summary>
public sealed class AgentStrategyTests
{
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

    /// <summary>Chains intent revisions and resolves the inferred snapshot for each linked deck.</summary>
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
        Assert.Equal("combo resource", Assert.Single(Assert.Single(afterNext.GetCardIntents(firstDeck.RevisionId)).Roles));
        Assert.Equal("interaction", Assert.Single(Assert.Single(afterNext.GetCardIntents(nextDeck.RevisionId)).Roles));
    }

    /// <summary>Reopens persisted intent history and verifies that a rejected revision left the store unchanged.</summary>
    [Fact]
    public void Revise_StorePersistsAndRejectsAtomically()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("D"));
        try
        {
            var runId = Guid.NewGuid();
            var deck = CreateDeck();
            var userIntent = new AgentCardIntent { CardId = Guid.NewGuid(), Authority = AgentAuthority.User };
            var now = new DateTimeOffset(2026, 12, 12, 18, 0, 0, TimeSpan.Zero);
            var clock = new FixedClock(now);
            var duration = TimeSpan.FromMinutes(5);
            var spec = new AgentRunSpec
            {
                RunId = runId,
                InitialDeckHash = deck.DeckHash,
                CardIntents = [userIntent],
                Authorization = new AgentRunAuthorization
                {
                    AuthorizedBy = AgentAuthority.User,
                    RunFamilyId = runId,
                    InputHash = deck.DeckHash,
                    Budget = new AgentBudgetSeal
                    {
                        Limits = new AgentBudget { Duration = duration },
                        StartedAt = now,
                        Deadline = now + duration,
                    },
                },
            };
            var key = runId.ToString("D");
            var store = new AgentRunStore(root, new LocalVolumeProbe(), clock);
            Assert.Null(store.Create(spec, deck).Error);
            var inferred = new AgentCardIntent { CardId = Guid.NewGuid(), CastIntent = AgentCastIntent.Conditional };
            var first = CreateRevision(deck, inferred);
            Assert.Null(store.ReviseIntent(key, first).Error);

            var reopenedStore = new AgentRunStore(root, new LocalVolumeProbe(), new FixedClock(now.AddSeconds(1)));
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
