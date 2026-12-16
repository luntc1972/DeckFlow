using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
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

            var before = await AssignAsync(services, baseline, categoryOptions, oracleTagRoles, featureFlags, cancellationToken);
            if (BudgetOmission(budget) is { } baselineOmission)
            {
                return Omit(baselineOmission);
            }

            var after = await AssignAsync(services, candidate, categoryOptions, oracleTagRoles, featureFlags, cancellationToken);
            if (BudgetOmission(budget) is { } candidateOmission)
            {
                return Omit(candidateOmission);
            }

            if (snapshot != await ReadSnapshotAsync(cancellationToken))
            {
                return Omit("local knowledge changed during measurement");
            }

            var cardFactHashes = before.ResolvedCards.Concat(after.ResolvedCards)
                .GroupBy(card => CutLabCardNames.Normalize(card.Name), CutLabCardNames.Comparer)
                .Select(cards => cards.Select(card => AgentLocalFingerprint.Hash(card)).Distinct(StringComparer.Ordinal).ToArray())
                .ToArray();
            if (cardFactHashes.Any(hashes => hashes.Length > 1))
            {
                return Omit("Scryfall card facts changed during role measurement.");
            }

            // Use the same facts and knowledge identity for both members of this comparison.
            var evidenceHash = AgentLocalFingerprint.Hash(new
            {
                Knowledge = snapshot,
                CardFacts = cardFactHashes.SelectMany(hashes => hashes).Order(StringComparer.Ordinal).ToArray()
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

                measurements[revision.RevisionId] = indexes.ToDictionary(index => index, index =>
                    AgentRoleCountMeasure.CreateMeasurement(spec, revision, index,
                        AgentRoleCountMeasure.Measure(revision, assignments, context.Classification.CategoryDataAvailable,
                            assignmentSucceeded: true, subject: spec.Goals[index].Subject), evidenceHash, observedAt, categoryLookupMode,
                        oracleTagRolesEnabled, oracleTagRolesApplied, oracleTagRoleIndexHash));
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
        IOracleTagRoleIndexProvider? oracleTagRoles, IFeatureFlagCache? featureFlags, CancellationToken cancellationToken)
    {
        var pool = revision.Entries.GroupBy(entry => entry.CardId).Select(entries => new CutLabPoolCard
        {
            Name = cardNames[entries.Key],
            Quantity = entries.Sum(entry => entry.Quantity),
            IsCommander = entries.Any(entry => entry.Zone == AgentZone.CommandZone)
        }).ToArray();
        var commanders = pool.Where(card => card.IsCommander).Select(card => card.Name).ToArray();
        // Why: Combo data has no snapshot identity. Staples are also outside the sealed local snapshot.
        var builder = new CutLabAnalysisContextBuilder(
            services.GetRequiredService<IScryfallCardResolver>(), new CutLabResolvedCardCache(),
            services.GetRequiredService<ScryfallReferenceResolver>(), spellbook: null,
            categoryKnowledge: services.GetRequiredService<ICategoryKnowledgeReader>(),
            logger: services.GetService<ILogger<CutLabAnalysisContextBuilder>>(), commanderStapleProvider: null,
            oracleTagRoles: oracleTagRoles, featureFlags: featureFlags, categoryOptions: categoryOptions);
        // Why: Observe leaves PlayExperience at the Cut Lab request default.
        return await builder.BuildAsync(pool, string.Empty, commanders, cancellationToken: cancellationToken);
    }

    private static string? BudgetOmission(AgentObservationRequestBudget budget) =>
        budget.BlockedRequest ? AgentObservationRequestBudget.BlockedRequestReason
        : budget.Exceeded ? "Observation request cap exceeded."
        : null;
}
