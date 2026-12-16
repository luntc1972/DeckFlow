using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentCastabilityGoalProducer(
    AgentRunStore store,
    IReadOnlyDictionary<Guid, string> cardNames,
    TimeProvider clock,
    Func<AgentRunSpec, AgentObservationRequestBudget, ServiceProvider> buildServices,
    Func<HttpMessageHandler>? transportHandlerFactory = null) : IAgentGoalEvidenceProducer
{
    /// <inheritdoc />
    public IReadOnlyList<AgentGoalKind> GoalKinds { get; init; } = [AgentGoalKind.Castability];

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>> MeasureAsync(
        AgentRunState state, AgentDeckRevision baseline, AgentDeckRevision candidate,
        IReadOnlyList<int> goalIndexes, CancellationToken cancellationToken) =>
        MeasureAsync(state, baseline, candidate, goalIndexes,
            new AgentObservationRequestBudget(transportHandlerFactory, AgentCostTable.MaxDeckToolNestedRequests), cancellationToken);

    internal async Task<IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>> MeasureAsync(
        AgentRunState state, AgentDeckRevision baseline, AgentDeckRevision candidate,
        IReadOnlyList<int> goalIndexes, AgentObservationRequestBudget budget, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var spec = state.RunSpec;
        var indexes = goalIndexes.Where(index => spec.Goals[index].Kind == AgentGoalKind.Castability).ToArray();
        var measurements = new Dictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>();
        if (indexes.Length == 0)
        {
            return measurements;
        }

        // Why: The sealed permission covers cached and fallback facts as well as outgoing requests.
        if (!spec.Authorization.Providers.Any(permission => permission.Provider == AgentProvider.Scryfall
            && permission.AllowedData.Contains(AgentProviderData.CardId)))
        {
            return Omit("Sealed Scryfall CardId permission is required for castability.");
        }

        // Why: A RoleCount rejection must not discard a successful Castability lookup on the same budget.
        var blockedBeforeMeasurement = budget.BlockedRequest;
        var failureReason = "Castability card facts lookup failed.";
        try
        {
            var runId = state.RunId.ToString("D");
            var facts = new Dictionary<Guid, AgentCardFacts>();
            foreach (var revision in new[] { baseline, candidate })
            {
                foreach (var (id, row) in AgentObservationSession.ReadDeckCardFactsCache(store, runId, state, revision, clock))
                {
                    if (row is { Completeness: AgentEvidenceCompleteness.Complete, Facts: { Truncated: false } fact })
                    {
                        facts.TryAdd(id, fact);
                    }
                }
            }

            var ids = baseline.Entries.Concat(candidate.Entries).Select(entry => entry.CardId).Distinct().ToArray();
            var misses = ids.Where(id => !facts.ContainsKey(id)).ToArray();
            if (misses.Length > AgentCostTable.MaxDeckToolNestedRequests * AgentCostTable.MaxScryfallCollectionIds)
            {
                return Omit("Castability card facts request cap exceeded.");
            }

            if (misses.Length > 0)
            {
                await using var services = buildServices(spec, budget);
                var source = AgentObservationSession.ResolveCardFactsSource(services);
                foreach (var batch in misses.Chunk(AgentCostTable.MaxScryfallCollectionIds))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var fetched = await AgentObservationSession.FetchCardFactsAsync(
                        source, batch, includeRulings: false, countRequest: null, cancellationToken: cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (BudgetOmission(budget, blockedBeforeMeasurement) is { } budgetOmission)
                    {
                        return Omit(budgetOmission);
                    }

                    if (fetched is null)
                    {
                        return Omit("Scryfall collection unavailable.");
                    }

                    foreach (var row in fetched)
                    {
                        if (row is { Completeness: AgentEvidenceCompleteness.Complete, Facts: { Truncated: false } fact })
                        {
                            facts.Add(fact.CardId, fact);
                        }
                    }
                }
            }

            if (ids.Any(id => !facts.ContainsKey(id)))
            {
                return Omit("Castability card facts incomplete.");
            }

            if (ids.Any(id => !cardNames.TryGetValue(id, out var name) || string.IsNullOrWhiteSpace(name)))
            {
                return Omit("Castability canonical card names incomplete.");
            }

            failureReason = "Castability measurement failed.";
            var before = Measure(baseline);
            var after = Measure(candidate);
            // Both revisions use the same resolved facts snapshot, including cards unique to either deck.
            var cardFactsDigest = AgentLocalFingerprint.Hash(ids.Order().Select(id => facts[id]).ToArray());
            var observedAt = clock.GetUtcNow();
            AddMeasurements(baseline, before, observedAt);
            AddMeasurements(candidate, after, observedAt);
            return measurements;

            void AddMeasurements(AgentDeckRevision revision, AgentCastabilityResult result, DateTimeOffset observed)
            {
                var diagnostic = result.Value is null ? null : "Card facts SHA-256: " + AgentLocalFingerprint.Hash(
                    revision.Entries.Select(entry => entry.CardId).Distinct().Order().Select(id => facts[id]).ToArray());
                measurements[revision.RevisionId] = indexes.ToDictionary(index => index, _ =>
                {
                    var measurement = AgentCastabilityMeasure.CreateMeasurement(spec, revision, result, observed, cardFactsDigest);
                    return measurement.Evidence is { } evidence
                        ? measurement with { Evidence = evidence with { Diagnostic = diagnostic } }
                        : measurement;
                });
            }

            AgentCastabilityResult Measure(AgentDeckRevision revision)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = AgentCastabilityMeasure.Measure(spec, revision, facts, cardNames);
                cancellationToken.ThrowIfCancellationRequested();
                return result;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Omit(BudgetOmission(budget, blockedBeforeMeasurement) ?? failureReason);
        }

        IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>> Omit(string reason)
        {
            var omissions = indexes.ToDictionary(index => index, _ => new AgentGoalMeasurement { OmissionReason = reason });
            measurements[baseline.RevisionId] = omissions;
            measurements[candidate.RevisionId] = omissions;
            return measurements;
        }
    }

    private static string? BudgetOmission(AgentObservationRequestBudget budget, bool blockedBeforeMeasurement) =>
        budget.Exceeded ? "Observation request cap exceeded."
        : budget.BlockedRequest && !blockedBeforeMeasurement ? AgentObservationRequestBudget.BlockedRequestReason
        : null;
}
