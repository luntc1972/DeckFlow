using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.Core.Agent;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Configuration;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.FeatureFlags;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using DeckFlow.Core.Integration;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentRoleCountGoalProducer(
    AgentRunStore store,
    string dataDir,
    IReadOnlyDictionary<Guid, string> cardNames,
    TimeProvider clock,
    Func<HttpMessageHandler>? transportHandlerFactory = null,
    Action<IServiceCollection>? configureServices = null,
    AgentRunDeckRulings? deckRulings = null) : IAgentGoalEvidenceProducer
{
    /// <inheritdoc />
    public IReadOnlyList<AgentGoalKind> GoalKinds { get; init; } = [AgentGoalKind.RoleCount];

    /// <inheritdoc />
    public Task<bool> HasOutdatedEvidenceAsync(
        AgentRunState state, AgentDeckRevision baseline, AgentDeckRevision candidate,
        IReadOnlyList<int> goalIndexes, CancellationToken cancellationToken)
    {
        if (deckRulings is null)
        {
            return Task.FromResult(false);
        }

        try
        {
            var evidence = (from revisionId in new[] { baseline.RevisionId, candidate.RevisionId }
                            let goals = state.GoalMeasurements.GetValueOrDefault(revisionId)
                            from index in goalIndexes
                            where state.RunSpec.Goals[index].Kind == AgentGoalKind.RoleCount
                            let stored = goals?.GetValueOrDefault(index)?.Evidence
                            where stored is { Status: AgentEvidenceStatus.Available }
                            select stored!).ToArray();
            // Why: Without stored role-count evidence, there is no rulings identity to compare.
            if (evidence.Length == 0)
            {
                return Task.FromResult(false);
            }

            var rulings = deckRulings.Read();
            if (rulings.IsNotNamed)
            {
                return Task.FromResult(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var identity = ComputeRulingsIdentity(rulings);
            return Task.FromResult(evidence.Any(stored =>
                !string.Equals(stored.Fingerprint.ResponseHash, identity, StringComparison.Ordinal)));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Why: If freshness cannot be checked, returning the stored preview avoids spending an observation.
            return Task.FromResult(false);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>> MeasureAsync(
        AgentRunState state, AgentDeckRevision baseline, AgentDeckRevision candidate,
        IReadOnlyList<int> goalIndexes, CancellationToken cancellationToken = default) =>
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

        if (!AgentRunAuthorization.AllowsProviderData(spec.Authorization.Providers, AgentProvider.Scryfall, AgentProviderData.CardName))
        {
            return Omit("Sealed Scryfall CardName permission is required for role assignment.");
        }

        try
        {
            var rulings = deckRulings?.Read();
            if (rulings is { IsNotNamed: false })
            {
                // Why: The synchronous read can wait on a lock without observing cancellation.
                cancellationToken.ThrowIfCancellationRequested();
            }

            var overrides = rulings?.Rulings is { } saved ? CutLabRulingOverrides.ToRoleOverrides(saved) : null;
            var rulingsIdentity = ComputeRulingsIdentity(rulings);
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

            var baselinePool = CreatePool(baseline);
            var candidatePool = CreatePool(candidate);
            // Why: Combo data has no snapshot identity. Staples are also outside the sealed local snapshot.
            var cache = new CutLabResolvedCardCache();
            var builder = new CutLabAnalysisContextBuilder(
                services.GetRequiredService<IScryfallCardResolver>(), cache,
                services.GetRequiredService<ScryfallReferenceResolver>(), spellbook: null,
                categoryKnowledge: services.GetRequiredService<ICategoryKnowledgeReader>(),
                logger: services.GetService<ILogger<CutLabAnalysisContextBuilder>>(), commanderStapleProvider: null,
                oracleTagRoles: oracleTagRoles, featureFlags: featureFlags, categoryOptions: categoryOptions);
            var lookupMisses = new HashSet<Guid>();
            var (_, pinnedFacts) = await store.WithPinnedGoalFactsAsync(state.RunId.ToString("D"), async pinned =>
            {
                await ResolveAsync(baselinePool, pinned);
                if (BudgetOmission(budget) is null)
                {
                    await ResolveAsync(candidatePool, pinned);
                }

                return true;
            }, cancellationToken);
            if (BudgetOmission(budget) is { } omission)
            {
                return Omit(omission);
            }

            var before = await AssignAsync(baselinePool, pinnedFacts);
            before = ApplyOverrides(before, baselinePool);
            var after = await AssignAsync(candidatePool, pinnedFacts);
            after = ApplyOverrides(after, candidatePool);

            CutLabAnalysisContext ApplyOverrides(CutLabAnalysisContext context, Dictionary<Guid, CutLabPoolCard> pool)
            {
                if (overrides is null or { Count: 0 })
                {
                    return context;
                }

                // Why: The sanitizer needs resolved type lines while assignment and caching use the original pool.
                var sanitizerPool = pool.Select(entry => entry.Value with
                {
                    TypeLine = pinnedFacts.RoleCount.GetValueOrDefault(entry.Key)?.TypeLine ?? string.Empty
                }).ToArray();
                return CutLabRoleOverrideRules.ApplyToContext(context, overrides, sanitizerPool, CommanderNames(sanitizerPool));
            }

            async Task ResolveAsync(Dictionary<Guid, CutLabPoolCard> pool, AgentPinnedGoalFacts pinned)
            {
                var cards = pool.Values.ToArray();
                var poolKey = CutLabResolvedCardCache.ComputePoolKey(cards);
                var pinnedCards = pool.Keys.Select(id => pinned.RoleCount.GetValueOrDefault(id))
                    .OfType<ScryfallCardData>().ToArray();
                var pinnedMisses = pool.Where(entry => lookupMisses.Contains(entry.Key) && !pinned.RoleCount.ContainsKey(entry.Key))
                    .Select(entry => entry.Value.Name).ToArray();
                cache.Set(poolKey, pinnedCards, pinnedMisses);
                var resolved = await builder.ResolvePoolCardsAsync(cards, poolKey: poolKey, cancellationToken: cancellationToken);
                cache.TryGetKnownMissingNames(poolKey, out var missingNames);
                var resolvedByName = resolved.Cards.ToDictionary(
                    card => CutLabCardNames.Normalize(card.Name), CutLabCardNames.Comparer);
                foreach (var (id, poolCard) in pool)
                {
                    var name = CutLabCardNames.Normalize(poolCard.Name);
                    if (resolvedByName.TryGetValue(name, out var card))
                    {
                        pinned.TryPinRoleCount(id, card);
                    }
                    else if (missingNames?.Contains(name) == true)
                    {
                        lookupMisses.Add(id);
                    }
                }
            }

            Task<CutLabAnalysisContext> AssignAsync(Dictionary<Guid, CutLabPoolCard> pool, AgentPinnedGoalFacts pinned)
            {
                var cards = pool.Values.ToArray();
                var poolKey = CutLabResolvedCardCache.ComputePoolKey(cards);
                var resolved = pool.Keys.Select(id => pinned.RoleCount.GetValueOrDefault(id))
                    .OfType<ScryfallCardData>().ToArray();
                var unresolved = pool.Where(entry => !pinned.RoleCount.ContainsKey(entry.Key))
                    .Select(entry => entry.Value.Name).ToArray();
                // Why: Use the winning facts; unresolved names have already had their lookup opportunity.
                cache.Set(poolKey, resolved, unresolved);
                var commanders = CommanderNames(cards);
                return builder.BuildAsync(cards, string.Empty, commanders, poolKey: poolKey, cancellationToken: cancellationToken);
            }

            static string[] CommanderNames(CutLabPoolCard[] cards) =>
                cards.Where(card => card.IsCommander).Select(card => card.Name).ToArray();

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
                        ? measurement with
                        {
                            Evidence = evidence with
                            {
                                Diagnostic = diagnostic,
                                // Why: The rulings identity keeps evidence from different rulings from being compared.
                                Fingerprint = rulingsIdentity is null
                                    ? evidence.Fingerprint
                                    : evidence.Fingerprint with { ResponseHash = rulingsIdentity }
                            }
                        }
                        : measurement;
                });
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Omit(BudgetOmission(budget) ?? "Role assignment failed.");
        }

        IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>> Omit(string reason) =>
            AgentGoalMeasurementOmissions.Omit(measurements, indexes, baseline.RevisionId, candidate.RevisionId, reason);
    }

    // Why: A failed read needs its own identity so counts taken without rulings are never compared with counts taken with them.
    internal static string? ComputeRulingsIdentity(AgentRunDeckRulingsResult? rulings) =>
        rulings is { IsNotNamed: false }
            ? AgentLocalFingerprint.Hash(new
            {
                Overrides = rulings.Rulings is { } saved ? CutLabRulingOverrides.ToRoleOverrides(saved) : null,
                rulings.Problem
            })
            : null;

    private async Task<string> ReadSnapshotAsync(CancellationToken cancellationToken)
    {
        var categories = await AgentLocalFingerprint.ReadAsync(dataDir, "category-knowledge.db", cancellationToken);
        var feedback = await AgentLocalFingerprint.ReadAsync(dataDir, "feedback.db", cancellationToken);
        return AgentLocalFingerprint.Hash(new { Categories = categories, Feedback = feedback });
    }

    private Dictionary<Guid, CutLabPoolCard> CreatePool(AgentDeckRevision revision) =>
        revision.Entries.GroupBy(entry => entry.CardId).ToDictionary(entries => entries.Key, entries => new CutLabPoolCard
        {
            Name = cardNames[entries.Key],
            Quantity = entries.Sum(entry => entry.Quantity),
            IsCommander = entries.Any(entry => entry.Zone == AgentZone.CommandZone)
        });

    private static string? BudgetOmission(AgentObservationRequestBudget budget) =>
        budget.BlockedRequest ? AgentObservationRequestBudget.BlockedRequestReason
        : budget.Exceeded ? "Observation request cap exceeded."
        : null;
}
