using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Configuration;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentRoleCountGoalProducer(
    AgentRunStore store,
    string dataDir,
    IReadOnlyDictionary<Guid, string> cardNames,
    TimeProvider clock,
    Func<HttpMessageHandler>? transportHandlerFactory = null,
    Action<IServiceCollection>? configureServices = null) : IAgentGoalEvidenceProducer
{
    /// <inheritdoc />
    public IReadOnlyList<AgentGoalKind> GoalKinds { get; init; } = [AgentGoalKind.RoleCount];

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
        var indexes = goalIndexes.Where(index => spec.Goals[index].Kind == AgentGoalKind.RoleCount).ToArray();
        var measurements = new Dictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>();
        if (indexes.Length == 0)
        {
            return measurements;
        }

        if (spec.Authorization.KnowledgeSource != AgentProvider.Local)
        {
            return Omit("knowledge snapshot not identifiable");
        }

        if (!spec.Authorization.Providers.Any(permission => permission.Provider == AgentProvider.Scryfall
            && permission.AllowedData.Contains(AgentProviderData.CardName)))
        {
            return Omit("Sealed Scryfall CardName permission is required for role assignment.");
        }

        try
        {
            var snapshot = await ReadSnapshotAsync(cancellationToken);
            await using var services = AgentToolHost.Build(
                new AgentToolHostOptions(AgentKnowledgeSource.Local, dataDir, AppContext.BaseDirectory, null),
                budget, sealedFlags: spec.ToolSettings.FeatureFlags, configureServices: configureServices);

            // Why: Both revisions and their evidence must use the same effective lookup configuration.
            var categoryOptions = Options.Create(services.GetService<IOptions<CutLabCategoryOptions>>()?.Value
                ?? new CutLabCategoryOptions());
            string categoryLookupMode = categoryOptions.Value.Mode.ToString();
            var oracleTagRoles = services.GetService<IOracleTagRoleIndexProvider>();
            var featureFlags = services.GetService<IFeatureFlagCache>();
            bool oracleTagRolesEnabled = featureFlags.IsExplicitlyEnabled(CutLabTagRoleMerger.OracleTagRolesFlagKey);
            // Why: A missing or empty index contributes no roles, even when a provider is registered.
            var index = oracleTagRolesEnabled && oracleTagRoles?.Index is { Roles.Count: > 0 } loadedIndex
                ? loadedIndex
                : null;
            bool oracleTagRolesApplied = index is not null;
            // Why: The bundled index is loaded once. Hash its mappings so a data refresh changes the evidence identity.
            string? oracleTagRoleIndexHash = index is not null
                ? AgentLocalFingerprint.Hash(index.Roles.OrderBy(entry => entry.Key).Select(entry => new
                {
                    OracleId = entry.Key,
                    Roles = entry.Value.Order(StringComparer.Ordinal).ToArray(),
                }).ToArray())
                : null;

            var (before, after) = await store.WithPinnedGoalFactsAsync(state.RunId.ToString("D"), async pinned =>
            {
                var baselineContext = await AssignAsync(
                    services, baseline, categoryOptions, oracleTagRoles, featureFlags, pinned, cancellationToken);
                if (BudgetOmission(budget) is not null)
                {
                    return (baselineContext, (CutLabAnalysisContext?)null);
                }

                var candidateContext = await AssignAsync(
                    services, candidate, categoryOptions, oracleTagRoles, featureFlags, pinned, cancellationToken);
                return (baselineContext, (CutLabAnalysisContext?)candidateContext);
            });
            if (BudgetOmission(budget) is { } omission)
            {
                return Omit(omission);
            }

            if (after is null)
            {
                return Omit("Role assignment failed.");
            }

            if (snapshot != await ReadSnapshotAsync(cancellationToken))
            {
                return Omit("local knowledge changed during measurement");
            }

            var evidenceHash = AgentLocalFingerprint.Hash(new
            {
                Knowledge = snapshot,
                CardFactsSnapshot = AgentRunStore.GoalFactsSnapshotId(state.RunId)
            });
            cancellationToken.ThrowIfCancellationRequested();
            var observedAt = clock.GetUtcNow();
            AddMeasurements(baseline, before);
            AddMeasurements(candidate, after);
            return measurements;

            void AddMeasurements(AgentDeckRevision revision, CutLabAnalysisContext context)
            {
                var resolvedNames = context.ResolvedCards.Select(card => CutLabCardNames.Normalize(card.Name))
                    .ToHashSet(CutLabCardNames.Comparer);
                var assignments = new Dictionary<Guid, AgentRoleCountCardAssignment>();
                foreach (var entry in revision.Entries)
                {
                    if (cardNames.TryGetValue(entry.CardId, out var name)
                        && context.RolesByCardName.TryGetValue(name, out var roles))
                    {
                        assignments[entry.CardId] = new AgentRoleCountCardAssignment
                        {
                            Resolved = resolvedNames.Contains(CutLabCardNames.Normalize(name)),
                            Roles = roles.ToHashSet(StringComparer.Ordinal)
                        };
                    }
                }

                // Why: The source identity is shared by the run, while this digest describes only this deck.
                var diagnostic = "Card facts SHA-256: " + AgentLocalFingerprint.Hash(
                    context.ResolvedCards.OrderBy(card => card.Name, StringComparer.Ordinal).ToArray());
                measurements[revision.RevisionId] = indexes.ToDictionary(index => index, index =>
                {
                    var measurement = AgentRoleCountMeasure.CreateMeasurement(spec, revision, index,
                        AgentRoleCountMeasure.Measure(revision, assignments, context.Classification.CategoryDataAvailable,
                            assignmentSucceeded: true, subject: spec.Goals[index].Subject), evidenceHash, observedAt, categoryLookupMode,
                        oracleTagRolesEnabled, oracleTagRolesApplied, oracleTagRoleIndexHash);
                    return measurement.Evidence is { } evidence
                        ? measurement with { Evidence = evidence with { Diagnostic = diagnostic } }
                        : measurement;
                });
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Omit(BudgetOmission(budget) ?? "Role assignment failed.");
        }

        IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>> Omit(string reason)
        {
            var omissions = indexes.ToDictionary(index => index, _ => new AgentGoalMeasurement { OmissionReason = reason });
            measurements[baseline.RevisionId] = omissions;
            measurements[candidate.RevisionId] = omissions;
            return measurements;
        }
    }

    private async Task<string> ReadSnapshotAsync(CancellationToken cancellationToken)
    {
        var categories = await AgentLocalFingerprint.ReadAsync(dataDir, "category-knowledge.db", cancellationToken);
        var feedback = await AgentLocalFingerprint.ReadAsync(dataDir, "feedback.db", cancellationToken);
        return AgentLocalFingerprint.Hash(new { Categories = categories, Feedback = feedback });
    }

    private async Task<CutLabAnalysisContext> AssignAsync(
        IServiceProvider services, AgentDeckRevision revision, IOptions<CutLabCategoryOptions> categoryOptions,
        IOracleTagRoleIndexProvider? oracleTagRoles, IFeatureFlagCache? featureFlags, AgentPinnedGoalFacts pinned,
        CancellationToken cancellationToken)
    {
        var pool = revision.Entries.GroupBy(entry => entry.CardId).Select(entries => new CutLabPoolCard
        {
            Name = cardNames[entries.Key],
            Quantity = entries.Sum(entry => entry.Quantity),
            IsCommander = entries.Any(entry => entry.Zone == AgentZone.CommandZone)
        }).ToArray();
        var commanders = pool.Where(card => card.IsCommander).Select(card => card.Name).ToArray();
        // Why: Combo data has no snapshot identity. Staples are also outside the sealed local snapshot.
        var cache = new CutLabResolvedCardCache();
        var builder = new CutLabAnalysisContextBuilder(
            services.GetRequiredService<IScryfallCardResolver>(), cache,
            services.GetRequiredService<ScryfallReferenceResolver>(), spellbook: null,
            categoryKnowledge: services.GetRequiredService<ICategoryKnowledgeReader>(),
            logger: services.GetService<ILogger<CutLabAnalysisContextBuilder>>(), commanderStapleProvider: null,
            oracleTagRoles: oracleTagRoles, featureFlags: featureFlags, categoryOptions: categoryOptions);
        // Why: Observe leaves PlayExperience at the Cut Lab request default.
        var ids = revision.Entries.Select(entry => entry.CardId).Distinct().ToArray();
        var pinnedCards = ids.Select(id => pinned.RoleCount.GetValueOrDefault(id)).OfType<ScryfallCardData>().ToArray();
        var pinnedMisses = ids.Where(id => pinned.RoleCount.TryGetValue(id, out var card) && card is null)
            .Select(id => cardNames[id]).ToArray();
        var poolKey = CutLabResolvedCardCache.ComputePoolKey(pool);
        if (pinnedCards.Length > 0 || pinnedMisses.Length > 0)
        {
            cache.Set(poolKey, pinnedCards, pinnedMisses);
        }

        var context = await builder.BuildAsync(pool, string.Empty, commanders,
            poolKey: poolKey, cancellationToken: cancellationToken);
        cache.TryGetKnownMissingNames(poolKey, out var missingNames);
        var resolvedByName = context.ResolvedCards.ToDictionary(
            card => CutLabCardNames.Normalize(card.Name), CutLabCardNames.Comparer);
        foreach (var id in ids)
        {
            var name = CutLabCardNames.Normalize(cardNames[id]);
            if (resolvedByName.TryGetValue(name, out var card))
            {
                pinned.RoleCount.TryAdd(id, card);
            }
            else if (missingNames?.Contains(name) == true)
            {
                pinned.RoleCount.TryAdd(id, null);
            }
        }

        return context;
    }

    private static string? BudgetOmission(AgentObservationRequestBudget budget) =>
        budget.BlockedRequest ? AgentObservationRequestBudget.BlockedRequestReason
        : budget.Exceeded ? "Observation request cap exceeded."
        : null;
}
