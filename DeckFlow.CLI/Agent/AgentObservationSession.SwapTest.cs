using System.Text.Json;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Commands;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using DeckFlow.Core.Models;
using DeckFlow.Web.Services.Goldfish;

namespace DeckFlow.CLI.Agent;

public sealed partial class AgentObservationSession
{
    internal const string SwapTest = "swap-test";

    internal Task<AgentRunStoreResult<AgentEvidence<ObservedSwapTest>>> ObserveSwapTestAsync(
        AgentKnowledgeSource source, AgentSwapTestPlan plan, AgentDeckRevision revision, AgentCommandCardCatalog catalog,
        AgentMode mode, int seed, CancellationToken cancellationToken)
    {
        var sourceId = revision.RevisionId.ToString("D");
        var decks = new Dictionary<string, DeckEntry[]>
        {
            [sourceId] = catalog.EntriesFor(revision).ToArray(),
        };
        var parameters = new
        {
            plan.Variants,
            Keep = plan.Keep.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
            plan.Bracket,
            Seed = seed,
            CardRulesHash = GoldfishCardRules.Default.Hash,
        };
        var request = new SwapRequest(sourceId, null, plan.Variants, plan.Keep);

        return ObserveAsync<SwapObservationPayload, ObservedSwapTest>(
            source, SwapTest, parameters, [],
            async (services, token) =>
            {
                var (data, warnings, readingsHash) = await SwapTestPipeline.RunAsync(
                    request, plan.Bracket, seed, new SwapTestFile(), useSavedReadings: true, services,
                    mode == AgentMode.Tune ? CheckCommanderLegality : null, token).ConfigureAwait(false);
                return new AgentToolOutcome(new SwapObservationPayload(data, warnings, readingsHash), null, [], null);
            },
            payload => (payload.Data.Variants.Count == 0, AgentEvidenceCompleteness.Complete),
            cancellationToken,
            project: payload => new ObservedSwapTest(
                plan.BracketDefaulted, SwapTester.SimulatorVersion, payload.ReadingsHash, payload.Data.CardRulesHash,
                SerializeComparison(payload.Data),
                payload.Warnings.Select(warning => AgentUntrustedText.FromProvider(AgentToolRunner.Redact(warning, _apiKey))).ToArray()),
            configureServices: services => ConfigureDeckToolServices(services, decks, _ => { }));

        static void CheckCommanderLegality(PreparedSwapTest prepared)
        {
            if (prepared.IllegalIncoming.Count > 0)
            {
                throw new AgentToolInputException($"'{prepared.IllegalIncoming[0]}' is not legal in Commander.");
            }
        }
    }

    private JsonElement SerializeComparison(SwapTestData data)
    {
        // Use the standalone DTO so every measurement and verdict stays aligned with swap-test.
        var options = AgentToolJson.Options(pretty: false);
        AgentToolRunner.AddRedaction(options, _apiKey);
        return JsonSerializer.SerializeToElement(data, options);
    }

    private sealed record SwapObservationPayload(SwapTestData Data, IReadOnlyList<string> Warnings, string? ReadingsHash);
}
