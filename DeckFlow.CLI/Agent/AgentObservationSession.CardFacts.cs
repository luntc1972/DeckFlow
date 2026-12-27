using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Web.Services.Modular;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.Agent;

public sealed partial class AgentObservationSession
{
    private const string CardFactsTool = "card-facts";
    private const int CardFactsSchemaVersion = 4;

    // Why: Keep a single observation within one collection batch, including when all IDs miss the cache.
    private const int MaxCardFactsPerCall = AgentCostTable.MaxScryfallCollectionIds;
    private static readonly AgentSourceFingerprint CardFactsSource = new()
    {
        Source = "scryfall",
        RemoteEndpoint = "https://api.scryfall.com/",
    };

    /// <summary>Observes at most 75 card positions in input order. Null or empty IDs represent unresolved names.</summary>
    public async Task<AgentRunStoreResult<AgentEvidence<IReadOnlyList<AgentCardFactEvidence>>>> ObserveCardFactsAsync(
        IReadOnlyList<Guid?> canonicalIds, bool includeRulings = false, CancellationToken cancellationToken = default)
    {
        var opened = _store.Open(_runId);
        if (opened.Value is not { } state)
        {
            return Failure<IReadOnlyList<AgentCardFactEvidence>>(opened.Error!.Value);
        }

        if (RevisionTargetError(state) is { } targetError)
        {
            return Failure<IReadOnlyList<AgentCardFactEvidence>>(targetError);
        }

        var revisionResult = _store.ReadRevision(_runId, _expectedRevisionId ?? state.CurrentRevisionId);
        if (revisionResult.Value is not { } revision)
        {
            return Failure<IReadOnlyList<AgentCardFactEvidence>>(revisionResult.Error!.Value);
        }

        var authorization = state.RunSpec.Authorization;
        var reserved = _store.Reserve(_runId, AgentOperation.Observe, SourceContext(authorization), revision.RevisionId);
        if (reserved.Value is not { } reservation)
        {
            return Failure<IReadOnlyList<AgentCardFactEvidence>>(reserved.Error!.Value);
        }

        var deadline = authorization.Budget.Deadline;
        var evidence = new AgentEvidence<IReadOnlyList<AgentCardFactEvidence>>
        {
            SchemaVersion = CardFactsSchemaVersion,
            EvidenceId = reservation.ReservationId,
            Tool = CardFactsTool,
            Provider = AgentProvider.Scryfall,
            DeckRevisionId = revision.RevisionId,
            IntentRevisionId = revision.IntentRevisionId,
            Settings = state.RunSpec.ToolSettings with { Parameters = new Dictionary<string, string>() },
            ObservedAt = _clock.GetUtcNow(),
            Fingerprint = CardFactsSource,
        };

        var transportBudget = new AgentObservationRequestBudget(_transportHandlerFactory);
        var logicalRequests = 0;
        var cacheKeys = new List<string>();
        AgentErrorCode? error = null;
        try
        {
            var count = canonicalIds.Count;
            Guid?[] ids = count <= MaxCardFactsPerCall
                ? canonicalIds.Select(id => id == Guid.Empty ? null : id).ToArray() : [];
            evidence = evidence with { ParameterHash = AgentLocalFingerprint.Hash(new { count, ids, includeRulings }) };
            ThrowIfExpired(deadline);
            using var deadlineCancellation = new ObservationDeadline(deadline, _clock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadlineCancellation.Token);
            var token = linked.Token;
            token.ThrowIfCancellationRequested();

            if (count > MaxCardFactsPerCall)
            {
                error = AgentErrorCode.CardFactsCardinality;
                evidence = Failed(evidence, AgentEvidenceStatus.Blocked, "Card facts accept at most 75 input positions.");
            }
            else
            {
                (evidence, error) = await CollectCardFactsAsync(state, evidence, ids, includeRulings,
                    transportBudget, CountRequest, () => logicalRequests > AgentCostTable.MaxNestedRequests, cacheKeys, token);
            }
        }
        catch (Exception exception)
        {
            (error, var status, var reason) = ClassifyFailure(exception, deadline, cancellationToken,
                transportBudget.Exceeded || logicalRequests > AgentCostTable.MaxNestedRequests, transportBudget.BlockedRequest);
            evidence = Failed(evidence, status, reason);
        }

        var incident = evidence.Status is AgentEvidenceStatus.Partial or AgentEvidenceStatus.Unavailable or AgentEvidenceStatus.BudgetExpired
            ? new AgentObservationHealth
            {
                Source = AgentProvider.Scryfall,
                Tool = CardFactsTool,
                ParameterHash = evidence.ParameterHash,
                ObservedAt = evidence.ObservedAt,
                Status = evidence.Status,
                Reason = evidence.Diagnostic!,
            }
            : null;
        var completed = _store.CompleteObservation(_runId, reservation.ReservationId,
            error is null ? AgentReservationStatus.Succeeded : AgentReservationStatus.Failed, evidence, incident,
            error is null ? cacheKeys : []);
        return completed.Error is { } storageError
            ? Failure<IReadOnlyList<AgentCardFactEvidence>>(storageError)
            : new AgentRunStoreResult<AgentEvidence<IReadOnlyList<AgentCardFactEvidence>>> { Value = evidence, Error = error };

        void CountRequest()
        {
            if (AgentCostTable.Observation(++logicalRequests).Error is not null)
            {
                throw new InvalidOperationException("Observation request cap exceeded.");
            }
        }
    }

    private async Task<(AgentEvidence<IReadOnlyList<AgentCardFactEvidence>> Evidence, AgentErrorCode? Error)> CollectCardFactsAsync(
        AgentRunState state, AgentEvidence<IReadOnlyList<AgentCardFactEvidence>> evidence,
        IReadOnlyList<Guid?> ids, bool includeRulings, AgentObservationRequestBudget transportBudget,
        Action countRequest, Func<bool> exceeded, List<string> cacheKeys, CancellationToken cancellationToken)
    {
        var authorization = state.RunSpec.Authorization;
        var distinctIds = ids.OfType<Guid>().Distinct().ToArray();
        if (distinctIds.Length > 0 && !AgentRunAuthorization.AllowsProviderData(authorization.Providers, AgentProvider.Scryfall, AgentProviderData.CardId))
        {
            return (Failed(evidence, AgentEvidenceStatus.Blocked, "Scryfall card facts are outside the sealed provider authorization."),
                AgentErrorCode.UnsupportedProvider);
        }

        var keys = CardFactsCacheKeys(distinctIds, evidence.DeckRevisionId, evidence.IntentRevisionId,
            evidence.Settings, includeRulings);
        var latest = _store.Open(_runId);
        if (latest.Value is not { } current)
        {
            return (Failed(evidence, AgentEvidenceStatus.Unavailable, "Observation state could not be reopened."), latest.Error);
        }

        var rows = ReadCardFactsCache(current, keys);
        var misses = distinctIds.Where(id => !rows.ContainsKey(id)).ToArray();
        DateTimeOffset? responseAt = null;
        var deadline = authorization.Budget.Deadline;
        if (misses.Length > 0)
        {
            // Card facts only need the shared Scryfall services and do not consult category knowledge.
            var invocation = new AgentToolInvocation(CardFactsTool, AgentKnowledgeSource.Local, _dataDir, _contentRoot, Pretty: false)
            {
                RequiresKnowledge = false,
            };
            var result = await _execute(invocation, async (services, ct) =>
            {
                var source = ResolveCardFactsSource(services);
                var observed = await FetchCardFactsAsync(source, misses, includeRulings, countRequest, ct);
                return new AgentToolOutcome(observed, null, [], observed is null ? "Scryfall collection unavailable." : null);
            }, transportBudget, cancellationToken);

            ThrowIfExpired(deadline);
            cancellationToken.ThrowIfCancellationRequested();
            if (transportBudget.BlockedRequest)
            {
                return (Failed(evidence, AgentEvidenceStatus.Unavailable, AgentObservationRequestBudget.BlockedRequestReason), AgentErrorCode.ObservationFailed);
            }

            if (transportBudget.Exceeded || exceeded())
            {
                return (Failed(evidence, AgentEvidenceStatus.Unavailable, AgentObservationReasons.RequestCapExceeded), AgentErrorCode.NestedRequestCap);
            }

            if (!result.Ok || result.Data is not IReadOnlyList<AgentCardFactEvidence> fetched)
            {
                var error = result.Error?.Code == "provider-timeout"
                    ? AgentErrorCode.ObservationTimedOut : AgentErrorCode.ObservationFailed;
                return (Failed(evidence, AgentEvidenceStatus.Unavailable, "Scryfall card facts unavailable."), error);
            }

            responseAt = _clock.GetUtcNow();
            foreach (var row in fetched)
            {
                var id = row.CanonicalId!.Value;
                var fingerprint = CardFactsSource with
                {
                    ResponseHash = AgentLocalFingerprint.Hash(new { row.Facts, row.Rulings }),
                    ResponseObservedAt = responseAt,
                };
                rows.Add(id, row with { Fingerprint = fingerprint });
                if (!includeRulings || row.Rulings is not null)
                {
                    cacheKeys.Add(keys[id]);
                }
            }
        }

        ThrowIfExpired(deadline);
        cancellationToken.ThrowIfCancellationRequested();
        var positions = ids.Select(id => id is { } value && rows.TryGetValue(value, out var row)
            ? row : new AgentCardFactEvidence { CanonicalId = id }).ToArray();
        return (SummarizeCardFacts(evidence, positions, responseAt, includeRulings), null);
    }

    private AgentObservationSourceContext SourceContext(AgentRunAuthorization authorization)
    {
        var endpoint = authorization.KnowledgeSource == AgentProvider.ProductionCategories ? _categoryEndpoint?.AbsoluteUri : null;
        return new AgentObservationSourceContext
        {
            Source = authorization.KnowledgeSource,
            RemoteEndpoint = endpoint,
            ContextHash = AgentLocalFingerprint.Hash(new
            {
                DataDirectory = _dataDir,
                ContentRoot = _contentRoot,
                CategoryOrigin = endpoint,
            }),
        };
    }

    private static Dictionary<Guid, string> CardFactsCacheKeys(IEnumerable<Guid> ids, Guid deckRevisionId,
        Guid intentRevisionId, AgentToolSettings settings, bool includeRulings)
    {
        var cacheScope = AgentLocalFingerprint.Hash(new
        {
            SchemaVersion = CardFactsSchemaVersion,
            Tool = CardFactsTool,
            DeckRevisionId = deckRevisionId,
            IntentRevisionId = intentRevisionId,
            Settings = settings,
            SourceFingerprint = CardFactsSource,
            includeRulings,
        });
        return ids.ToDictionary(id => id, id => AgentLocalFingerprint.Hash(new { id, cacheScope }));
    }

    internal static Dictionary<Guid, AgentCardFactEvidence> ReadDeckCardFactsCache(
        AgentRunStore store, string runId, AgentRunState state, AgentDeckRevision revision, TimeProvider clock)
    {
        var settings = state.RunSpec.ToolSettings with { Parameters = new Dictionary<string, string>() };
        var keys = CardFactsCacheKeys(revision.Entries.Select(entry => entry.CardId).Distinct(),
            revision.RevisionId, revision.IntentRevisionId, settings, includeRulings: false);
        return ReadCardFactsCache(state, keys, clock.GetUtcNow(), hash => ReadCached<IReadOnlyList<AgentCardFactEvidence>>(store, runId, hash));
    }

    private Dictionary<Guid, AgentCardFactEvidence> ReadCardFactsCache(
        AgentRunState state, IReadOnlyDictionary<Guid, string> keys) =>
        ReadCardFactsCache(state, keys, _clock.GetUtcNow(), ReadCached<IReadOnlyList<AgentCardFactEvidence>>);

    private static Dictionary<Guid, AgentCardFactEvidence> ReadCardFactsCache(
        AgentRunState state, IReadOnlyDictionary<Guid, string> keys, DateTimeOffset now,
        Func<string, AgentEvidence<IReadOnlyList<AgentCardFactEvidence>>?> readCached)
    {
        var evidenceByHash = new Dictionary<string, AgentEvidence<IReadOnlyList<AgentCardFactEvidence>>?>(StringComparer.Ordinal);
        var rows = new Dictionary<Guid, AgentCardFactEvidence>();
        foreach (var (id, key) in keys)
        {
            if (!state.ObservationCache.TryGetValue(key, out var hash))
            {
                continue;
            }

            if (!evidenceByHash.TryGetValue(hash, out var cached))
            {
                cached = readCached(hash);
                evidenceByHash.Add(hash, cached);
            }

            if (cached is not { SchemaVersion: CardFactsSchemaVersion, Tool: CardFactsTool, Result: { } result })
            {
                continue;
            }

            var row = result.FirstOrDefault(entry => entry.CanonicalId == id && entry.Facts?.CardId == id);
            if (row?.Fingerprint is { ResponseHash: not null, ResponseObservedAt: { } time } fingerprint
                && fingerprint.Source == CardFactsSource.Source && fingerprint.RemoteEndpoint == CardFactsSource.RemoteEndpoint
                && time <= now && now - time < RemoteReuseWindow)
            {
                rows.Add(id, row with { ReusedEvidenceId = row.ReusedEvidenceId ?? cached.EvidenceId });
            }
        }

        return rows;
    }

    internal static IAgentCardFacts ResolveCardFactsSource(IServiceProvider services) =>
        services.GetService<IAgentCardFacts>() ?? services.GetRequiredService<AgentCommanderFactsResolver>();

    internal static async Task<IReadOnlyList<AgentCardFactEvidence>?> FetchCardFactsAsync(
        IAgentCardFacts source, IReadOnlyList<Guid> ids, bool includeRulings, Action? countRequest, CancellationToken cancellationToken)
    {
        countRequest?.Invoke();
        var received = await source.ResolveAsync(ids, cancellationToken);
        if (received is null)
        {
            return null;
        }

        var pending = ids.ToHashSet();
        var result = new List<AgentCardFactEvidence>();
        foreach (var facts in received)
        {
            if (!pending.Remove(facts.CardId))
            {
                continue;
            }

            AgentCardRulings? rulings = null;
            if (includeRulings)
            {
                cancellationToken.ThrowIfCancellationRequested();
                countRequest?.Invoke();
                rulings = await source.GetRulingsAsync(facts.CardId, cancellationToken);
            }

            var complete = !facts.Truncated
                && facts.Faces is { } faces
                && (faces.Count > 0 ? faces.All(face => face.OracleText is not null) : facts.OracleText is not null)
                && facts.Legalities is { Count: > 0 }
                && (!includeRulings || rulings is { Truncated: false } && rulings.Items.All(ruling => ruling.Comment is not null));
            result.Add(new AgentCardFactEvidence
            {
                CanonicalId = facts.CardId,
                Facts = facts,
                Rulings = rulings,
                Completeness = complete ? AgentEvidenceCompleteness.Complete : AgentEvidenceCompleteness.Partial,
            });
        }

        return result.ToArray();
    }

    private AgentEvidence<IReadOnlyList<AgentCardFactEvidence>> SummarizeCardFacts(
        AgentEvidence<IReadOnlyList<AgentCardFactEvidence>> evidence, IReadOnlyList<AgentCardFactEvidence> rows,
        DateTimeOffset? responseAt, bool includeRulings)
    {
        var partial = rows.Any(row => row.Completeness != AgentEvidenceCompleteness.Complete);
        var truncated = rows.Any(row => row.Facts?.Truncated == true || row.Rulings?.Truncated == true);
        var reused = rows.Select(row => row.ReusedEvidenceId).Distinct().ToArray();
        responseAt ??= rows.Select(row => row.Fingerprint?.ResponseObservedAt).Max();
        var warnings = new List<string>();
        if (rows.Any(row => row.Facts is null))
        {
            warnings.Add("Canonical card facts could not be verified for every input.");
        }

        if (includeRulings && rows.Any(row => row.Facts is not null && row.Rulings is null))
        {
            warnings.Add("Requested rulings were unavailable for one or more canonical cards.");
        }

        if (truncated)
        {
            warnings.Add("Oracle text or rulings were truncated.");
        }

        if (reused.Any(id => id is not null))
        {
            warnings.Add("Reused Scryfall evidence from the current comparison window.");
        }

        return evidence with
        {
            Result = rows,
            ReusedEvidenceId = reused.Length == 1 ? reused[0] : null,
            ObservedAt = responseAt ?? _clock.GetUtcNow(),
            Fingerprint = CardFactsSource with
            {
                ResponseHash = responseAt is null ? null : AgentLocalFingerprint.Hash(rows.Select(row => new { row.CanonicalId, ResponseHash = row.Fingerprint?.ResponseHash })
                    .ToArray()),
                ResponseObservedAt = responseAt,
            },
            Status = partial ? AgentEvidenceStatus.Partial : rows.Count == 0 ? AgentEvidenceStatus.NoData : AgentEvidenceStatus.Available,
            Completeness = partial ? AgentEvidenceCompleteness.Partial : AgentEvidenceCompleteness.Complete,
            Freshness = responseAt is null ? AgentEvidenceFreshness.Unknown : AgentEvidenceFreshness.Fresh,
            Diagnostic = partial ? "Some required card facts are unknown or truncated." : null,
            Warnings = warnings.ToArray(),
            Truncated = truncated,
        };
    }
}
