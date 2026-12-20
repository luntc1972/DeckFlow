using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Commander;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services.Bracket;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentBracketGoalProducer(
    string dataDir,
    IReadOnlyDictionary<Guid, string> cardNames,
    TimeProvider clock,
    Action<IServiceCollection>? configureServices = null)
{
    internal async Task<IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>> MeasureAsync(
        AgentRunState state, AgentDeckRevision baseline, AgentDeckRevision candidate,
        IReadOnlyList<int> goalIndexes, AgentObservationRequestBudget budget, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var spec = state.RunSpec;
        var indexes = goalIndexes.Where(index => spec.Goals[index].Kind == AgentGoalKind.Bracket).ToArray();
        var measurements = new Dictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>();
        if (indexes.Length == 0)
        {
            return measurements;
        }

        var settings = spec.ToolSettings;
        if (string.IsNullOrWhiteSpace(settings.CommanderRulesetId))
        {
            return Omit("The run has no sealed Commander ruleset.");
        }

        try
        {
            if (!string.Equals(settings.CommanderRulesetId, AgentToolOptions.Ruleset.RulesetId, StringComparison.Ordinal))
            {
                return Omit("The sealed Commander ruleset differs from the current ruleset.");
            }

            if (!AgentRunAuthorization.AllowsSpellbookObservation(spec.Authorization.Providers))
            {
                return Omit("Sealed Scryfall and Spellbook CardName permissions are required for bracket classification.");
            }

            var target = CommanderBracketCatalog.FindByNumber(settings.Bracket ?? 3)?.Number;
            if (target is null)
            {
                return Omit("The sealed run bracket is unsupported.");
            }

            var revisions = new[] { baseline, candidate }.DistinctBy(revision => revision.RevisionId).ToArray();
            var decks = revisions.ToDictionary(revision => revision.RevisionId.ToString("D"), revision => revision.Entries
                    .Select(card => AgentCommandCardCatalog.ToEntry(card, cardNames[card.CardId])).ToArray());
            await using var services = AgentToolHost.Build(
                new AgentToolHostOptions(AgentKnowledgeSource.Local, dataDir, AppContext.BaseDirectory, null),
                budget, sealedFlags: settings.FeatureFlags, needsLocalKnowledge: false,
                configureServices: serviceCollection =>
                {
                    AgentObservationSession.ConfigureDeckToolServices(serviceCollection, decks, _ => { });
                    configureServices?.Invoke(serviceCollection);
                });
            var classifier = services.GetRequiredService<IBracketClassificationService>();
            foreach (var revision in revisions)
            {
                var result = await classifier.ClassifyAsync(revision.RevisionId.ToString("D"), target,
                    AgentToolOptions.PlatformKey(null), deckName: null, declaredExtraTurnPlan: false, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (RequestOmissionReason() is { } reason)
                {
                    return Omit(reason);
                }

                var assessment = result.Assessment;
                var measurement = assessment.Facts.ComboEvidence.Status == CommanderComboEvidenceStatus.Unavailable
                    ? new AgentGoalMeasurement { OmissionReason = "Commander Spellbook combo data was unavailable." }
                    : assessment.IsProvisional
                        ? new AgentGoalMeasurement { OmissionReason = "The Commander bracket floor is provisional." }
                        : new AgentGoalMeasurement
                        {
                            Evidence = AgentGoalEvidenceEnvelope.Create(spec, revision, AgentGoalKind.Bracket,
                                new AgentGoalObservation { Value = assessment.Floor }, "1", clock.GetUtcNow())
                        };
                measurements[revision.RevisionId] = indexes.ToDictionary(index => index, _ => measurement);
            }

            return measurements;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Omit(RequestOmissionReason() ?? "Commander bracket classification was unavailable.");
        }

        string? RequestOmissionReason() =>
            budget.Exceeded ? "Observation request cap exceeded."
            : budget.BlockedRequest ? AgentObservationRequestBudget.BlockedRequestReason
            : null;

        IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>> Omit(string reason) =>
            AgentGoalMeasurementOmissions.Omit(measurements, indexes, baseline.RevisionId, candidate.RevisionId, reason);
    }
}
