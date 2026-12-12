using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Agent;

/// <summary>Resolves sealed and inferred card intent for a run's deck revisions.</summary>
public sealed class AgentIntentModel
{
    private readonly IReadOnlyList<AgentCardIntent> _userIntents;

    /// <summary>Creates a model from the user-confirmed intents in a sealed run spec.</summary>
    public AgentIntentModel(AgentRunSpec spec) : this(spec, Array.Empty<AgentIntentRevision>())
    {
    }

    internal AgentIntentModel(AgentRunSpec spec, IReadOnlyList<AgentIntentRevision> revisions)
        : this(Array.AsReadOnly(spec.CardIntents.Where(intent => intent.Authority == AgentAuthority.User)
            .Select(Snapshot).ToArray()), Array.AsReadOnly(revisions.Select(Snapshot).ToArray()))
    {
    }

    private AgentIntentModel(IReadOnlyList<AgentCardIntent> userIntents, IReadOnlyList<AgentIntentRevision> revisions)
    {
        _userIntents = userIntents;
        Revisions = revisions;
    }

    /// <summary>Gets the immutable inferred intent history in commit order.</summary>
    public IReadOnlyList<AgentIntentRevision> Revisions { get; }

    /// <summary>Gets sealed intents and the latest inferred intent snapshot.</summary>
    /// <param name="deckRevisionId">The deck revision being read, for provenance only.</param>
    public IReadOnlyList<AgentCardIntent> GetCardIntents(Guid deckRevisionId)
    {
        // Why: A deck change cannot retract inferred intent without a new evidence-backed intent revision.
        var inferred = Revisions.LastOrDefault()?.InferredIntents;
        return inferred is null ? _userIntents : Array.AsReadOnly(_userIntents.Concat(inferred).ToArray());
    }

    /// <summary>Returns a new model with the inferred snapshot appended, or a typed error.</summary>
    /// <remarks>The base revision is the head of the run's intent history.</remarks>
    public AgentRunStoreResult<AgentIntentModel> Revise(AgentDeckRevision deckRevision, AgentIntentRevision revision)
    {
        if (revision.RevisionId == Guid.Empty || revision.DeckRevisionId == Guid.Empty
            || revision.InferredIntents is null || revision.EvidenceIds is null
            || revision.InferredIntents.Any(intent =>
                intent is null || intent.Roles is null || intent.EvidenceIds is null))
        {
            return AgentRunStoreResult<AgentIntentModel>.Failure(AgentErrorCode.InvalidRunInput);
        }

        var snapshot = Snapshot(revision);

        // Why: An inferred snapshot cannot replace or omit anything from the separate user seal.
        var confirmedCards = _userIntents.Select(intent => intent.CardId).ToHashSet();
        if (snapshot.InferredIntents.Any(intent => confirmedCards.Contains(intent.CardId)))
        {
            return AgentRunStoreResult<AgentIntentModel>.Failure(AgentErrorCode.UserConfirmedIntentImmutable);
        }

        if (revision.DeckRevisionId != deckRevision.RevisionId)
        {
            return AgentRunStoreResult<AgentIntentModel>.Failure(AgentErrorCode.RevisionNotFound);
        }

        if (revision.BaseRevisionId != Revisions.LastOrDefault()?.RevisionId)
        {
            return AgentRunStoreResult<AgentIntentModel>.Failure(AgentErrorCode.StaleRevision);
        }

        if (string.IsNullOrWhiteSpace(snapshot.Reason) || !snapshot.EvidenceIds.Any(id => id != Guid.Empty)
            || Revisions.Any(existing => existing.RevisionId == snapshot.RevisionId)
            || snapshot.InferredIntents.Any(intent => intent.CardId == Guid.Empty
                || intent.Authority != AgentAuthority.Model || intent.Confidence is < 0m or > 1m))
        {
            return AgentRunStoreResult<AgentIntentModel>.Failure(AgentErrorCode.InvalidRunInput);
        }

        return AgentRunStoreResult<AgentIntentModel>.Success(
            new AgentIntentModel(_userIntents, Array.AsReadOnly(Revisions.Append(snapshot).ToArray())));
    }

    /// <summary>Assesses eligible targets and labels the raw castability rows with their intent limitations.</summary>
    /// <param name="deckRevisionId">The deck revision being assessed, for provenance only.</param>
    /// <param name="candidateCardIds">The canonical IDs eligible for castability before filtering by intent.</param>
    /// <param name="assessTarget">Computes the unchanged manabase castability row for an eligible target.</param>
    /// <returns>Raw results for the eligible targets and an assessment-level limitation flag.</returns>
    public AgentCastabilityAssessment AssessCastability(
        Guid deckRevisionId,
        IReadOnlyList<Guid> candidateCardIds,
        Func<Guid, CardCastability> assessTarget)
    {
        var intentsByCard = GetCardIntents(deckRevisionId).ToLookup(intent => intent.CardId);
        var targets = new List<AgentCastabilityTarget>();
        var excludedNeverCastCardIds = new List<Guid>();
        var hasIntentLimitation = false;
        foreach (var cardId in candidateCardIds.Distinct())
        {
            var cardIntents = intentsByCard[cardId];
            // Why: MainDeck is the existing zone value for ordinary hand casting. A null zone is unspecified.
            hasIntentLimitation |= cardIntents.Any(intent =>
                intent.CastIntent is AgentCastIntent.Never or AgentCastIntent.Conditional
                || intent.IntendedZone is not null and not AgentZone.MainDeck);

            var castIntents = cardIntents.Select(intent => intent.CastIntent);
            if (castIntents.Contains(AgentCastIntent.Never))
            {
                excludedNeverCastCardIds.Add(cardId);
                continue;
            }

            var castIntent = AgentCastIntent.Unknown;
            if (castIntents.Contains(AgentCastIntent.Conditional))
            {
                castIntent = AgentCastIntent.Conditional;
            }
            else if (castIntents.Any() && castIntents.All(intent => intent == AgentCastIntent.Normal))
            {
                castIntent = AgentCastIntent.Normal;
            }

            targets.Add(new AgentCastabilityTarget
            {
                CardId = cardId,
                CastIntent = castIntent,
                RawCastability = assessTarget(cardId),
            });
        }

        return new AgentCastabilityAssessment
        {
            Targets = targets.AsReadOnly(),
            HasIntentLimitation = hasIntentLimitation,
            ExcludedNeverCastCardIds = excludedNeverCastCardIds.AsReadOnly(),
        };
    }

    private static AgentCardIntent Snapshot(AgentCardIntent intent) => intent with
    {
        Roles = Array.AsReadOnly(intent.Roles.ToArray()),
        EvidenceIds = Array.AsReadOnly(intent.EvidenceIds.ToArray()),
    };

    private static AgentIntentRevision Snapshot(AgentIntentRevision revision) => revision with
    {
        InferredIntents = Array.AsReadOnly(revision.InferredIntents.Select(Snapshot).ToArray()),
        EvidenceIds = Array.AsReadOnly(revision.EvidenceIds.ToArray()),
    };
}
