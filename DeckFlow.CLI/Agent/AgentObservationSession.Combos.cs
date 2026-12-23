using DeckFlow.Core.Agent;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;

namespace DeckFlow.CLI.Agent;

public sealed partial class AgentObservationSession
{
    private static AgentComboInventory ProjectSpellbookInventory(
        AgentEvidence<ObservedSpellbook> evidence,
        AgentRunSpec spec,
        AgentDeckRevision revision,
        IReadOnlyList<DeckEntry> entries,
        IReadOnlyDictionary<string, AgentResolvedCardIdentity> identities,
        CommanderSpellbookProof? rawProof,
        IReadOnlyList<string> packageIds,
        CancellationToken cancellationToken)
    {
        var byName = identities.GroupBy(pair => CardNormalizer.Normalize(pair.Key), StringComparer.Ordinal)
            .Where(group => group.Select(pair => pair.Value.CardId).Distinct().Count() == 1)
            .ToDictionary(group => group.Key, group => group.First().Value.CardId, StringComparer.Ordinal);
        var submittedDeck = entries.Where(entry => IsCommander(entry)
                || entry.Board.Equals("mainboard", StringComparison.OrdinalIgnoreCase))
            .Select(entry => new AgentCardQuantity
            {
                CardId = identities[entry.Name].CardId,
                Quantity = entry.Quantity,
                Zone = IsCommander(entry) ? AgentZone.CommandZone : AgentZone.MainDeck,
            }).ToArray();

        var sentNames = rawProof?.Submission.GroupBy(card => card.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group =>
            {
                var names = group.SelectMany(card => card.EntryNames).ToArray();
                return (Ids: EntryIds(names), IsShared: names.Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any());
            }, StringComparer.OrdinalIgnoreCase);
        var included = evidence.Result?.IncludedCombos.Select(combo => BindPath(
            combo.InventoryDetails, combo.CardNames, combo.Results, null, combo.ManaValueNeeded)).ToArray() ?? [];
        var almostIncluded = evidence.Result?.AlmostIncludedCombos.Select(combo => BindPath(
            combo.InventoryDetails,
            [.. combo.CardsInDeck, combo.MissingCard],
            combo.Results,
            combo.MissingCard,
            null)).ToArray() ?? [];

        // Why: A provider result for a different submission cannot establish facts about the sealed revision.
        var revisionQuantities = DeckQuantities(revision.Entries);
        var matchesRevision = rawProof is null
            ? DeckQuantities(submittedDeck).SetEquals(revisionQuantities)
            : rawProof.HasFullCoverage && MatchesSubmission(rawProof.Submission);
        AgentSpellbookProofInput? proof = null;
        if (rawProof is not null)
        {
            var reasons = rawProof.ScanFailures.Select(MapScanReason).ToHashSet();
            var candidates = new List<AgentSpellbookCandidate>();
            foreach (var candidate in rawProof.Candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var combo = candidate.Combo;
                var path = BindPath(AgentObservationSanitizer.ToAgentPath(combo.InventoryDetails),
                    combo.CardNames, combo.Results, null, combo.ManaValueNeeded, reasons);
                if (path.Pieces.All(piece => piece.CardId.HasValue))
                {
                    candidates.Add(new AgentSpellbookCandidate { PackageId = packageIds[candidate.TargetIndex], Path = path });
                }
            }

            proof = new AgentSpellbookProofInput
            {
                RequestHash = rawProof.RequestHash,
                CoverageReason = rawProof.CoverageFailure switch
                {
                    SpellbookSubmissionFailure.UnrepresentableBoard => AgentSpellbookCoverageReason.UnrepresentableBoard,
                    SpellbookSubmissionFailure.EntryNotSent => AgentSpellbookCoverageReason.EntryNotSent,
                    null when !matchesRevision => AgentSpellbookCoverageReason.EntryNotSent,
                    null => null,
                    _ => throw new ArgumentOutOfRangeException(nameof(rawProof.CoverageFailure)),
                },
                Scan = rawProof.ScanState switch
                {
                    SpellbookScanState.Complete when reasons.Count == 0 => AgentSpellbookScan.Complete,
                    SpellbookScanState.Complete or SpellbookScanState.Incomplete => AgentSpellbookScan.Incomplete,
                    _ => throw new ArgumentOutOfRangeException(nameof(rawProof.ScanState)),
                },
                ScanReasons = reasons.ToArray(),
                Candidates = candidates,
            };
        }

        cancellationToken.ThrowIfCancellationRequested();
        return AgentComboInventory.Build(evidence, spec, revision.Entries, included, almostIncluded,
            evidence.Result?.Truncation, matchesDeckRevision: matchesRevision, proof: proof);

        Guid[] EntryIds(IEnumerable<string> names) => names
            .Select(name => identities.TryGetValue(name, out var identity) ? identity.CardId : Guid.Empty)
            .Distinct().ToArray();

        bool MatchesSubmission(IReadOnlyList<SpellbookSubmittedCard> submission)
        {
            var quantities = new List<AgentCardQuantity>();
            foreach (var card in submission)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var ids = EntryIds(card.EntryNames);
                if (ids.Length == 0 || ids.Contains(Guid.Empty) || card.Zone is not ("commanders" or "main"))
                {
                    return false;
                }

                var zone = card.Zone == "commanders" ? AgentZone.CommandZone : AgentZone.MainDeck;
                if (ids.Length == 1)
                {
                    quantities.Add(new AgentCardQuantity { CardId = ids[0], Quantity = card.Quantity, Zone = zone });
                    continue;
                }

                // Why: A merged name can cover several deck entries without identifying a combo piece.
                var names = card.EntryNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
                var sources = entries.Where(entry => names.Contains(entry.Name) && (zone == AgentZone.CommandZone
                    ? IsCommander(entry) : entry.Board.Equals("mainboard", StringComparison.OrdinalIgnoreCase))).ToArray();
                if (sources.Sum(entry => (long)entry.Quantity) != card.Quantity)
                {
                    return false;
                }

                quantities.AddRange(sources.Select(entry => new AgentCardQuantity
                {
                    CardId = identities[entry.Name].CardId,
                    Quantity = entry.Quantity,
                    Zone = zone,
                }));
            }

            return DeckQuantities(quantities).SetEquals(revisionQuantities);
        }

        AgentComboPath BindPath(
            AgentComboPath? details,
            IReadOnlyList<string> names,
            IReadOnlyList<string> results,
            string? missing,
            int? manaValueNeeded,
            HashSet<AgentSpellbookScanReason>? scanReasons = null)
        {
            var path = details ?? new AgentComboPath();
            var pieces = path.Pieces.Count > 0 ? path.Pieces : names.Select(name => new AgentComboPiece { Name = name }).ToArray();
            return path with
            {
                Pieces = pieces.Select(piece =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var id = Guid.Empty;
                    if (sentNames is null)
                    {
                        id = piece.Name is { } name ? byName.GetValueOrDefault(CardNormalizer.Normalize(name)) : Guid.Empty;
                    }
                    else
                    {
                        var (ids, isShared) = piece.Name is { } sentName ? sentNames.GetValueOrDefault(sentName) : default;
                        // Why: A shared sent name is ambiguous for proof even if the entries resolve to the same card ID.
                        if (scanReasons is not null && isShared)
                        {
                            scanReasons.Add(AgentSpellbookScanReason.AmbiguousIdentity);
                        }
                        else if (ids is [var cardId] && cardId != Guid.Empty)
                        {
                            id = cardId;
                        }
                        else
                        {
                            scanReasons?.Add(ids?.Count(mappedId => mappedId != Guid.Empty) > 1
                                ? AgentSpellbookScanReason.AmbiguousIdentity : AgentSpellbookScanReason.UnboundName);
                        }
                    }
                    var isMissing = string.Equals(piece.Name, missing, StringComparison.OrdinalIgnoreCase);
                    return piece with
                    {
                        CardId = id == Guid.Empty ? null : id,
                        DeckZone = submittedDeck.FirstOrDefault(entry => entry.CardId == id)?.Zone,
                        IsMissing = isMissing,
                    };
                }).ToArray(),
                Results = results,
                ManaValueNeeded = manaValueNeeded ?? path.ManaValueNeeded,
            };
        }
    }

    private static IReadOnlyList<(string PackageId, IReadOnlyList<string> EntryNames)>? GetSpellbookProofTargets(
        AgentRunSpec spec, IReadOnlyList<DeckEntry> entries, IReadOnlyDictionary<string, AgentResolvedCardIdentity> identities)
    {
        var required = spec.Constraints.RequiredPackages.Where(package => package.RequiresSpellbookEvidence).ToArray();
        // Why: An empty target list still enables proof mode so unsupported packages get a verdict.
        return required.Length == 0 ? null : required
            .Where(package => package.RequiredConditions.Count == 0 && package.Cards.All(card => card.Quantity <= 1))
            .Select(package => (package.Id, (IReadOnlyList<string>)entries
                .Where(entry => package.Cards.Any(card => card.CardId == identities[entry.Name].CardId))
                .Select(entry => entry.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray())).ToArray();
    }

    private static AgentEvidenceCompleteness ClassifySpellbookProof(
        SpellbookResultTruncation? truncation, CommanderSpellbookProof proof) => truncation switch
        {
            { IncludedTotal: null } or null => AgentEvidenceCompleteness.Unknown,
            { IncludedTruncated: false, AlmostTruncated: false } when proof.ScanState == SpellbookScanState.Complete
                => AgentEvidenceCompleteness.Complete,
            _ => AgentEvidenceCompleteness.Partial,
        };

    private static string? DescribePartialSpellbookResponse(
        CommanderSpellbookResult result, AgentSpellbookProof? projectedProof = null)
    {
        var scanReasons = projectedProof?.ScanReasons ?? result.Proof!.ScanFailures.Select(MapScanReason).ToArray();
        var reasons = scanReasons.OrderBy(reason => reason).Select(reason => reason switch
        {
            AgentSpellbookScanReason.MalformedRow => "The provider returned a malformed included row.",
            AgentSpellbookScanReason.MissingBucket => "The provider's included bucket could not be read.",
            AgentSpellbookScanReason.MoreResults => "The provider had more results that were not read.",
            AgentSpellbookScanReason.PaginationUnknown => "The provider did not say whether there were more results.",
            AgentSpellbookScanReason.ResolverFailure => "The name resolver failed to resolve a deck card name for the lookup.",
            AgentSpellbookScanReason.DroppedPiece => "The provider omitted a usable card name for a combo piece.",
            AgentSpellbookScanReason.UnresolvedName => "A deck card name could not be resolved for the lookup.",
            // Why: A projection-only binding failure still uses the provider-row diagnostic.
            AgentSpellbookScanReason.UnboundName when result.Proof?.ScanFailures.Contains(SpellbookScanFailure.UnboundName) == true =>
                "An included combo piece could not be matched to a submitted deck entry.",
            AgentSpellbookScanReason.UnboundName => "A provider row could not be matched to the deck.",
            AgentSpellbookScanReason.AmbiguousIdentity => "A provider row has an ambiguous card identity.",
            _ => throw new ArgumentOutOfRangeException(nameof(reason)),
        }).Distinct().ToList();
        if (result.Truncation?.AlmostTotal is null || CommanderSpellbookService.HasMalformedAlmostIncludedRows(result))
        {
            reasons.Add("The provider's almost-included bucket could not be fully read.");
        }

        if (projectedProof?.Coverage == AgentSpellbookCoverage.Unsupported)
        {
            reasons.Add("The provider request did not cover the full deck.");
        }

        return reasons.Count == 0 ? null : string.Join(" ", reasons);
    }

    private static AgentSpellbookScanReason MapScanReason(SpellbookScanFailure reason) => reason switch
    {
        SpellbookScanFailure.MalformedRow => AgentSpellbookScanReason.MalformedRow,
        SpellbookScanFailure.MissingBucket => AgentSpellbookScanReason.MissingBucket,
        SpellbookScanFailure.DroppedPiece => AgentSpellbookScanReason.DroppedPiece,
        SpellbookScanFailure.UnresolvedName => AgentSpellbookScanReason.UnresolvedName,
        SpellbookScanFailure.ResolverFailure => AgentSpellbookScanReason.ResolverFailure,
        SpellbookScanFailure.UnboundName => AgentSpellbookScanReason.UnboundName,
        SpellbookScanFailure.MoreResults => AgentSpellbookScanReason.MoreResults,
        SpellbookScanFailure.PaginationUnknown => AgentSpellbookScanReason.PaginationUnknown,
        SpellbookScanFailure.AmbiguousIdentity => AgentSpellbookScanReason.AmbiguousIdentity,
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };

    private static HashSet<(Guid CardId, AgentZone Zone, long Quantity)> DeckQuantities(IReadOnlyList<AgentCardQuantity> deck) =>
        deck.GroupBy(entry => (entry.CardId, entry.Zone))
            .Select(group => (group.Key.CardId, group.Key.Zone, group.Sum(entry => (long)entry.Quantity))).ToHashSet();

    private static bool IsCommander(DeckEntry entry) => entry.Board.Equals("commander", StringComparison.OrdinalIgnoreCase);
}
