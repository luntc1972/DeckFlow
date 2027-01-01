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

    internal string SwapTestSimulatorVersion { get; set; } = SwapTester.SimulatorVersion;

    internal async Task<AgentRunStoreResult<AgentEvidence<ObservedSwapTest>>> ObserveSwapTestAsync(
        AgentKnowledgeSource source, AgentSwapTestPlan plan, AgentDeckRevision revision,
        AgentCommandCardCatalog catalog, AgentMode mode, int seed, CancellationToken cancellationToken)
    {
        string simulatorVersion = SwapTestSimulatorVersion;
        string? readingsHash = await GoldfishReadingFiles.ReadHashAsync(_dataDir, cancellationToken);
        var parameters = new { plan.Variants, plan.Keep, plan.Bracket, plan.BracketDefaulted, Seed = seed };
        var settingsFingerprint = AgentLocalFingerprint.Hash(new
        {
            SimulatorVersion = simulatorVersion,
            ProjectionVersion = 2,
            ReadingsHash = readingsHash,
        });
        string deckSource = revision.RevisionId.ToString("D");
        var decks = new Dictionary<string, DeckEntry[]> { [deckSource] = catalog.EntriesFor(revision).ToArray() };
        var request = new SwapRequest(deckSource, null, plan.Variants, plan.Keep);
        bool readingsMatch = false;

        return await ObserveAsync<ObservedSwapTest, ObservedSwapTest>(source, SwapTest, parameters, [],
            async (services, token) =>
            {
                var (data, warnings, usedReadingsHash) = await SwapTestPipeline.RunAsync(
                    request, plan.Bracket, seed, new SwapTestFile(), useSavedReadings: true, services,
                    prepared =>
                    {
                        if (mode == AgentMode.Tune)
                        {
                            if (prepared.IllegalIncoming.FirstOrDefault() is { } illegal)
                            {
                                throw new AgentToolInputException($"'{illegal}' is not legal in Commander.");
                            }

                            if (prepared.UnknownLegalityIncoming.FirstOrDefault() is { } unknown)
                            {
                                throw new AgentToolInputException($"Commander legality for '{unknown}' is unknown.");
                            }
                        }
                    }, token);
                readingsMatch = readingsHash is not null && readingsHash == usedReadingsHash;
                if (plan.BracketDefaulted)
                    warnings = [.. warnings, "The run has no bracket, so bracket 4 was used."];

                return new AgentToolOutcome(ProjectSwapTest(data, plan.BracketDefaulted, simulatorVersion, warnings),
                    null, [], null);
            },
            _ => (false, AgentEvidenceCompleteness.Complete), cancellationToken,
            project: result => result,
            configureServices: services => ConfigureDeckToolServices(services, decks, _ => { }),
            settingsFingerprint: settingsFingerprint,
            canCache: _ => readingsMatch,
            showInputErrors: true);
    }

    private static ObservedSwapPairedEvidence? Paired(SwapTestPairedEvidenceData? evidence) =>
        evidence is null ? null : new(evidence.Games, evidence.BothWin, evidence.BeforeOnly, evidence.AfterOnly,
            evidence.NeitherWin, evidence.AccessedEither,
            evidence.AccessedOutcomes is { } outcomes
                ? new(outcomes.BothWin, outcomes.BeforeOnly, outcomes.AfterOnly, outcomes.NeitherWin)
                : null,
            evidence.LowerPercentagePoints, evidence.UpperPercentagePoints);

    /// <summary>Projects swap-test data into the stored observation format.</summary>
    internal ObservedSwapTest ProjectSwapTest(SwapTestData data, bool bracketDefaulted, string simulatorVersion,
        IReadOnlyList<string> warnings)
    {
        var trust = data.TrustCheck;
        var coverage = trust.Coverage;
        var observedCoverage = new ObservedSwapCoverage(coverage.NonlandCopies, coverage.FullCopies, coverage.ApproximateCopies,
            coverage.ApproximateUnreadLines?.Select(card => new ObservedSwapApproximateUnreadCard(Text(card.Name),
                card.Lines.Select(OracleLine).ToArray())).ToArray(),
            coverage.Approximation is { } approximation
                ? new ObservedSwapApproximation(approximation.Exact, approximation.Approximate, approximation.PartlyRead,
                    approximation.NotRead, approximation.CheckedCopies, approximation.UncheckedCopies,
                    approximation.Cards.Select(card => new ObservedSwapApproximateCard(Text(card.Name), card.Checked,
                        card.Readings.Select(reading => new ObservedSwapApproximateReading(Text(reading.Reason), reading.Checked))
                            .ToArray())).ToArray(), approximation.RespondsToOpponentCasts)
                : null,
            coverage.AiReadLineCopies, coverage.Share, coverage.PartialCards.Select(CoverageCard).ToArray(),
            coverage.NoneCards.Select(CoverageCard).ToArray(), Lines(coverage.IncompleteCommanders));

        var numbers = data.Variants.Select((variant, index) => (variant.Id, Number: index + 1))
            .ToDictionary(variant => variant.Id, variant => variant.Number, StringComparer.Ordinal);
        var observedTrust = new ObservedSwapTrust(
            trust.SupportedCombos.Select(combo => new ObservedSwapCombo(Lines(combo.CardNames), combo.Results)).ToArray(),
            trust.SkippedCombos.Select(combo => new ObservedSwapSkippedCombo(Lines(combo.CardNames), Text(combo.Reason),
                combo.NoSupportedPayoff)).ToArray(),
            trust.AddedSkippedCombos.Select(combo => new ObservedSwapAddedSkippedCombo(numbers[combo.Variant],
                Lines(combo.CardNames), Text(combo.Reason))).ToArray(),
            observedCoverage, trust.SwappedCards.Select(card => new ObservedSwapCardReading(Text(card.Name),
                card.ReadingStatus, card.Approximate, card.UnreadLines.Select(OracleLine).ToArray())).ToArray());

        return new ObservedSwapTest(data.Bracket, bracketDefaulted, data.Seed, simulatorVersion, data.HeadlineTurn,
            data.OpponentDelay, observedTrust, Interaction(data.Interaction),
            data.Variants.Select((variant, index) => new ObservedSwapVariant(index + 1,
                variant.Swaps.Select(swap => new ObservedSwapPair(Text(swap.Out), Text(swap.In))).ToArray(),
                variant.Verdict, variant.VerdictLabel, Lines(variant.Reasons), Lines(variant.GivesUp), Lines(variant.Notes),
                Lines(variant.FitsYourPlan), variant.ScreenedDifference,
                variant.Measurement is { } measurement ? new ObservedSwapMeasurement(measurement.CurrentWinPercent,
                    measurement.VariantWinPercent, measurement.DifferencePercentagePoints, measurement.MarginPercentagePoints,
                    measurement.CappedAverageWinTurnDifference,
                    measurement.OpponentWinRateDifferences, Paired(measurement.PairedHeadline),
                    Paired(measurement.PairedNormalPace)) : null,
                variant.ComboOdds is { } odds ? new ObservedSwapComboOdds(Text(odds.Meaning), odds.Rows, Lines(odds.TutorsCounted),
                    Lines(odds.TutorsNotCounted), odds.CombosAdded.Select(Lines).ToArray(),
                    odds.CombosRemoved.Select(Lines).ToArray()) : null,
                Interaction(variant.InteractionAfter), variant.CountedCardsAdded.Select(InteractionCard).ToArray(),
                variant.CountedCardsRemoved.Select(InteractionCard).ToArray())).ToArray(), Lines(warnings));

        ObservedSwapCoverageCard CoverageCard(GoldfishCoverage.Card card) =>
            new(Text(card.Name), card.Status, card.Lines.Select(OracleLine).ToArray());

        ObservedSwapOracleLine OracleLine(GoldfishOracleLine line) => new(Text(line.Text), line.Status,
            line.ApproximationReason is { } reason ? Text(reason) : null);

        ObservedSwapInteraction Interaction(SwapTestInteractionData interaction) =>
            new(interaction.Counts, interaction.Floors,
                interaction.Cards.Select(InteractionCard).ToArray(), Lines(interaction.UnclearCards));

        ObservedSwapInteractionCard InteractionCard(SwapTestInteractionCardData card) =>
            new(Text(card.Name), card.Copies, card.Jobs, card.Hits, card.FromOwner);

        IReadOnlyList<AgentUntrustedText> Lines(IEnumerable<string> lines) => lines.Select(Text).ToArray();

        AgentUntrustedText Text(string value) => AgentUntrustedText.FromProvider(AgentToolRunner.Redact(value, _apiKey));
    }
}
