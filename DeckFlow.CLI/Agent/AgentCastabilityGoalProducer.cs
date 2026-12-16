using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Manabase;
using DeckFlow.Web.Services.Modular;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.DependencyInjection;
using RestSharp;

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

        // Why: A pre-existing rejection on a shared budget does not invalidate a successful lookup.
        var blockedBeforeMeasurement = budget.BlockedRequest;
        var failureReason = "Castability card facts lookup failed.";
        try
        {
            var runId = state.RunId.ToString("D");
            var ids = baseline.Entries.Concat(candidate.Entries).Select(entry => entry.CardId).Distinct().ToArray();
            var (lookupOmission, pinnedFacts) = await store.WithPinnedGoalFactsAsync<string?>(runId, async pinned =>
            {
                foreach (var revision in new[] { baseline, candidate })
                {
                    foreach (var (id, row) in AgentObservationSession.ReadDeckCardFactsCache(store, runId, state, revision, clock))
                    {
                        if (row is { Completeness: AgentEvidenceCompleteness.Complete, Facts: { Truncated: false } fact })
                        {
                            pinned.Castability.TryAdd(id, fact);
                        }
                    }
                }

                var misses = ids.Where(id => !pinned.Castability.ContainsKey(id)).ToArray();
                if (misses.Length > AgentCostTable.MaxDeckToolNestedRequests * AgentCostTable.MaxScryfallCollectionIds)
                {
                    return "Castability card facts request cap exceeded.";
                }

                if (misses.Length > 0)
                {
                    await using var services = buildServices(spec, budget);
                    var source = services.GetService<IAgentCardFacts>();
                    ExactGoalFactsResolver? exact = null;
                    if (source is null)
                    {
                        if (spec.Authorization.KnowledgeSource == AgentProvider.Local
                            && spec.Goals.Any(goal => goal.Kind == AgentGoalKind.RoleCount)
                            && spec.Authorization.Providers.Any(permission => permission.Provider == AgentProvider.Scryfall
                                && permission.AllowedData.Contains(AgentProviderData.CardName)))
                        {
                            // Why: The exact collection response contains both projections. Reuse it for role assignment.
                            exact = new ExactGoalFactsResolver(services.GetRequiredService<IScryfallCardResolver>());
                            source = new AgentCommanderFactsResolver(exact);
                        }
                        else
                        {
                            source = AgentObservationSession.ResolveCardFactsSource(services);
                        }
                    }
                    foreach (var batch in misses.Chunk(AgentCostTable.MaxScryfallCollectionIds))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var fetched = await AgentObservationSession.FetchCardFactsAsync(
                            source, batch, includeRulings: false, countRequest: null, cancellationToken: cancellationToken);
                        cancellationToken.ThrowIfCancellationRequested();
                        if (BudgetOmission(budget, blockedBeforeMeasurement) is { } budgetOmission)
                        {
                            return budgetOmission;
                        }

                        if (fetched is null)
                        {
                            return "Scryfall collection unavailable.";
                        }

                        var complete = fetched.Where(row => row is
                        { Completeness: AgentEvidenceCompleteness.Complete, Facts: { Truncated: false } })
                            .ToDictionary(row => row.Facts!.CardId, row => row.Facts!);
                        foreach (var id in batch)
                        {
                            if (!complete.TryGetValue(id, out var fact))
                            {
                                continue;
                            }

                            pinned.Castability.TryAdd(id, fact);
                            if (exact is not null && exact.Cards.TryGetValue(id, out var card)
                                && cardNames.TryGetValue(id, out var name))
                            {
                                pinned.RoleCount.TryAdd(id, card with { Name = name });
                            }
                        }
                    }
                }

                return null;
            }, cancellationToken);
            if (lookupOmission is not null)
            {
                return Omit(lookupOmission);
            }

            var facts = ids.Where(id => pinnedFacts.Castability.GetValueOrDefault(id) is not null)
                .ToDictionary(id => id, id => pinnedFacts.Castability[id]!);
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
            // Why: Evidence is compared across revisions. Keep each deck's facts digest in its diagnostic.
            var snapshotId = AgentRunStore.GoalFactsSnapshotId(state.RunId);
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
                    var measurement = AgentCastabilityMeasure.CreateMeasurement(spec, revision, result, observed, snapshotId);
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

    private sealed class ExactGoalFactsResolver(IScryfallCardResolver inner) : IScryfallCardResolver
    {
        internal Dictionary<Guid, ScryfallCardData> Cards { get; } = new();

        /// <inheritdoc />
        public async Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(
            RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted)
        {
            var response = await inner.ExecuteCollectionAsync(request, cancellationToken, onRequestAdmitted);
            if (response.Data?.Data is { } cards)
            {
                foreach (var card in cards)
                {
                    if (Guid.TryParse(card.Id, out var id))
                    {
                        Cards.TryAdd(id, ScryfallCardDataMapper.ToCardData(card));
                    }
                }
            }

            return response;
        }

        /// <inheritdoc />
        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken) =>
            inner.SearchFallbackCardAsync(cardName, cancellationToken);

        /// <inheritdoc />
        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken) =>
            inner.SearchPrintingFallbackCardAsync(cardName, cancellationToken);

        /// <inheritdoc />
        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken) =>
            inner.ResolveSingleAsync(cardName, cancellationToken);
    }

    private static string? BudgetOmission(AgentObservationRequestBudget budget, bool blockedBeforeMeasurement) =>
        budget.Exceeded ? "Observation request cap exceeded."
        : budget.BlockedRequest && !blockedBeforeMeasurement ? AgentObservationRequestBudget.BlockedRequestReason
        : null;
}
