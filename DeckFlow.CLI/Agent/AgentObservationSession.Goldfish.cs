using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

/// <summary>Collects the simulation evidence for a deck observation.</summary>
public sealed partial class AgentObservationSession
{
    internal const string Goldfish = "goldfish";

    /// <summary>Runs the Goldfisher observation and records its result in the session.</summary>
    internal Task<AgentRunStoreResult<AgentEvidence<AgentGoldfishResult>>> ObserveGoldfishAsync(
        AgentKnowledgeSource source,
        AgentRunState state,
        AgentDeckRevision revision,
        AgentGoldfishSettings settings,
        CancellationToken cancellationToken)
    {
        var package = state.RunSpec.Constraints.RequiredPackages.First(candidate => candidate.Id == settings.PackageId);
        var neverCast = state.GetIntentModel().GetCardIntents(revision.RevisionId)
            .Where(intent => intent.CastIntent == AgentCastIntent.Never)
            .Select(intent => intent.CardId).ToHashSet();
        var commanders = revision.Entries.Where(entry => entry.Zone == AgentZone.CommandZone)
            .Select(entry => entry.CardId).ToArray();

        return ObserveAsync<AgentGoldfishResult, AgentGoldfishResult>(source, Goldfish, settings, [], async (services, token) =>
        {
            var rows = ReadDeckCardFactsCache(_store, _runId, state, revision, _clock);
            var misses = revision.Entries.Select(entry => entry.CardId).Distinct().Where(id => !rows.ContainsKey(id)).ToArray();
            if (misses.Length > AgentCostTable.MaxDeckToolNestedRequests * AgentCostTable.MaxScryfallCollectionIds)
            {
                return new AgentToolOutcome(null, null, [], AgentObservationReasons.RequestCapExceeded);
            }

            if (misses.Length > 0)
            {
                if (!AgentRunAuthorization.AllowsProviderData(state.RunSpec.Authorization.Providers, AgentProvider.Scryfall, AgentProviderData.CardId))
                {
                    return new AgentToolOutcome(null, null, [], "Scryfall card facts are outside the sealed provider authorization.");
                }

                var factsSource = ResolveCardFactsSource(services);
                foreach (var batch in misses.Chunk(AgentCostTable.MaxScryfallCollectionIds))
                {
                    var fetched = await FetchCardFactsAsync(factsSource, batch, includeRulings: false, countRequest: null, cancellationToken: token);
                    if (fetched is null)
                    {
                        return new AgentToolOutcome(null, null, [], "Scryfall collection unavailable.");
                    }

                    foreach (var row in fetched)
                    {
                        if (row.CanonicalId is Guid canonicalId)
                        {
                            rows.Add(canonicalId, row);
                        }
                    }
                }
            }

            var deck = revision.Entries.Select(entry =>
            {
                var facts = rows.GetValueOrDefault(entry.CardId)?.Facts;
                var parsed = facts is null
                    ? new AgentGoldfishParseResult(entry.CardId, AgentGoldfishModelingStatus.Unmodeled, [])
                    : AgentGoldfishEffectParser.Parse(facts);
                return new AgentGoldfishDeckCard(entry.CardId, entry.Quantity, facts, parsed, neverCast.Contains(entry.CardId));
            }).ToArray();
            var result = AgentGoldfishSimulator.Simulate(deck, commanders, package, settings, revision.RevisionId.ToString("D"));
            return new AgentToolOutcome(result, null, [], null);
        }, _ => (false, AgentEvidenceCompleteness.Complete), cancellationToken, project: result => result);
    }
}
