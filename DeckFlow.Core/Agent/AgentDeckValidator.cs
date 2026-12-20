using System.Globalization;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Models;
using DeckFlow.Core.Modular;
using DeckFlow.Core.Normalization;

namespace DeckFlow.Core.Agent;

/// <summary>
/// Checks a canonical Commander deck against shared legality rules and the run's sealed card constraints.
/// Independent strategic, metric and Game Changer gates are not evaluated here.
/// </summary>
public sealed partial class AgentDeckValidator
{
    private readonly IAgentCommanderFacts _commanderFacts;
    private readonly IModularCardLegalityCatalog? _legalityCatalog;
    private readonly Func<AgentGameChangerList?>? _readGameChangerList;

    /// <summary>Creates a validator using local, already-resolved card facts.</summary>
    /// <param name="commanderFacts">Rules facts for the sealed commanders.</param>
    /// <param name="legalityCatalog">Card legality catalog; null means legality is unverified.</param>
    /// <param name="readGameChangerList">Reads the current shipped Game Changer list, if available.</param>
    public AgentDeckValidator(
        IAgentCommanderFacts commanderFacts,
        IModularCardLegalityCatalog? legalityCatalog,
        Func<AgentGameChangerList?>? readGameChangerList = null)
    {
        _commanderFacts = commanderFacts;
        _legalityCatalog = legalityCatalog;
        _readGameChangerList = readGameChangerList;
    }

    /// <summary>
    /// Validates a deck, including commander quantities and zones. Missing evidence blocks verification.
    /// </summary>
    /// <param name="spec">The sealed run specification.</param>
    /// <param name="deck">Canonical deck rows; each card must occur in exactly one row.</param>
    /// <param name="canonicalNames">
    /// Resolved full card names keyed by canonical ID, not user-entered aliases, face names, or printing names.
    /// Absent IDs or names are unverifiable.
    /// </param>
    /// <param name="requireComplete">True for an exactly 100-card final deck; false for mode-appropriate drafts.</param>
    /// <returns>Typed failures and unknowns, with the total count including commanders.</returns>
    public AgentDeckValidationResult Validate(
        AgentRunSpec spec,
        IReadOnlyList<AgentCardQuantity> deck,
        IReadOnlyDictionary<Guid, string> canonicalNames,
        bool requireComplete = true) =>
        ValidateCore(spec, deck, canonicalNames, requireComplete, assessFeasibility: false);

    internal AgentDeckValidationResult ValidateRevision(
        AgentRunSpec spec, IReadOnlyList<AgentCardQuantity> deck,
        IReadOnlyDictionary<Guid, string> canonicalNames, bool requireComplete) =>
        ValidateCore(spec, deck, canonicalNames, requireComplete, assessFeasibility: true);

    private AgentDeckValidationResult ValidateCore(
        AgentRunSpec spec, IReadOnlyList<AgentCardQuantity> deck,
        IReadOnlyDictionary<Guid, string> canonicalNames, bool requireComplete, bool assessFeasibility)
    {
        var failures = new List<AgentDeckValidationIssue>();
        var unknowns = new List<AgentDeckValidationIssue>();
        var quantities = Quantities(deck);
        var count = deck.Sum(entry => (long)entry.Quantity);
        if (!Enum.IsDefined(spec.Mode) || !string.Equals(spec.Format, "commander", StringComparison.OrdinalIgnoreCase))
        {
            Add(failures, AgentDeckValidationReason.InvalidRunSpec, "Unsupported deck mode or format.");
        }

        foreach (var entry in deck.Where(entry => entry.Quantity <= 0 || !Enum.IsDefined(entry.Zone)))
        {
            Add(failures, AgentDeckValidationReason.InvalidQuantity, entry.CardId.ToString());
        }

        if (count != DeckLegality.CommanderDeckSize
            && (requireComplete || !(spec.Mode == AgentMode.Trim && count > DeckLegality.CommanderDeckSize)
                && !(spec.Mode == AgentMode.Build && count < DeckLegality.CommanderDeckSize)))
        {
            Add(failures, AgentDeckValidationReason.CardCount, count.ToString(CultureInfo.InvariantCulture));
        }

        foreach (var group in deck.GroupBy(entry => entry.CardId).Where(group => group.Count() > 1))
        {
            Add(failures, AgentDeckValidationReason.DuplicateCard, group.Key.ToString());
        }

        var resolvedEntries = new List<DeckEntry>();
        var canonicalIdsByName = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var missingCommanderName = false;
        foreach (var entry in deck)
        {
            if (entry.CardId == Guid.Empty || !canonicalNames.TryGetValue(entry.CardId, out var name)
                || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(CardNormalizer.Normalize(name)))
            {
                Add(unknowns, AgentDeckValidationReason.CanonicalIdentityUnknown, entry.CardId.ToString());
                missingCommanderName |= entry.Zone == AgentZone.CommandZone;
                continue;
            }

            if (entry.Quantity > 0 && Enum.IsDefined(entry.Zone))
            {
                canonicalIdsByName.TryAdd(name, entry.CardId);
                resolvedEntries.Add(new DeckEntry
                {
                    Name = name,
                    NormalizedName = CardNormalizer.Normalize(name),
                    Quantity = entry.Quantity,
                    Board = entry.Zone == AgentZone.CommandZone ? "commander" : "mainboard"
                });
            }
        }

        foreach (var group in resolvedEntries
            .GroupBy(entry => CardNormalizer.Normalize(CommanderSearchKey.Normalize(entry.Name) ?? entry.Name), StringComparer.Ordinal)
            .Where(group => group.Count() > 1))
        {
            Add(failures, AgentDeckValidationReason.DuplicateCard, group.First().Name);
        }

        CheckCommanders(spec, deck, quantities, canonicalNames, failures, unknowns);
        var poolLimits = MainDeckPoolLimits(spec);
        CheckPool(spec, quantities, poolLimits, failures);
        // Why: Construction drafts can add required packages in later batches.
        var requirePackages = spec.Mode != AgentMode.Build || requireComplete || count >= DeckLegality.CommanderDeckSize;
        CheckConstraints(spec, quantities, failures, unknowns, requirePackages);
        CheckCardLegality(resolvedEntries, canonicalIdsByName, missingCommanderName, failures, unknowns);

        IReadOnlyDictionary<Guid, bool>? classifiedCards = null;
        var gameChangerCap = spec.Constraints.GameChangerCap.HasValue
            ? AgentGameChangerCap.Evaluate(spec, _readGameChangerList?.Invoke(), deck, canonicalNames, out classifiedCards)
            : null;
        if (gameChangerCap is { Status: AgentGameChangerCapStatus.Unknown })
        {
            Add(unknowns, AgentDeckValidationReason.GameChangerCapUnknown, gameChangerCap.Diagnostic!);
        }
        if (gameChangerCap is { Status: AgentGameChangerCapStatus.Fail })
        {
            Add(failures, AgentDeckValidationReason.GameChangerCap, gameChangerCap.Diagnostic!);
        }
        if (gameChangerCap is { RequiredGameChangerQuantity: { } required, Cap: var cap } && required > cap)
        {
            Add(failures, AgentDeckValidationReason.RequiredGameChangersExceedCap,
                FormattableString.Invariant($"Locked and required Game Changers total {required} against a cap of {cap}."));
        }

        return new AgentDeckValidationResult
        {
            Status = unknowns.Count > 0 ? AgentDeckValidationStatus.BlockedUnknown
                : failures.Count > 0 ? AgentDeckValidationStatus.Fail : AgentDeckValidationStatus.Pass,
            TotalCardCount = count,
            Failures = failures.AsReadOnly(),
            Unknowns = unknowns.AsReadOnly(),
            GameChangerCap = gameChangerCap,
            Feasibility = assessFeasibility
                ? CheckFeasibility(spec, quantities, poolLimits, failures, gameChangerCap, classifiedCards, count)
                : null
        };
    }

    private void CheckCommanders(
        AgentRunSpec spec,
        IReadOnlyList<AgentCardQuantity> deck,
        IReadOnlyDictionary<(Guid CardId, AgentZone Zone), long> quantities,
        IReadOnlyDictionary<Guid, string> canonicalNames,
        List<AgentDeckValidationIssue> failures,
        List<AgentDeckValidationIssue> unknowns)
    {
        if (spec.Commanders.Count is < 1 or > 2
            || spec.Commanders.Any(commander => commander.CardId == Guid.Empty || commander.Slot is < 1 or > 2)
            || spec.Commanders.Select(commander => commander.Slot).Distinct().Count() != spec.Commanders.Count
            || spec.Commanders.Select(commander => commander.CardId).Distinct().Count() != spec.Commanders.Count
            || deck.Count(entry => entry.Zone == AgentZone.CommandZone) != spec.Commanders.Count
            || spec.Commanders.Any(commander => quantities.GetValueOrDefault((commander.CardId, AgentZone.CommandZone)) != 1))
        {
            Add(failures, AgentDeckValidationReason.CommanderSlots, "Command zone must match the sealed commander slots.");
            return;
        }

        var commanders = spec.Commanders.OrderBy(commander => commander.Slot).ToArray();
        var known = new List<AgentCommanderFacts>();
        foreach (var commander in commanders)
        {
            var facts = _commanderFacts.GetFacts(commander.CardId);
            if (!AgentCommanderPairEligibility.IsKnown(facts))
            {
                Add(unknowns, AgentDeckValidationReason.CommanderEligibilityUnknown, commander.CardId.ToString());
                continue;
            }

            known.Add(facts!);
            if (!AgentCommanderPairEligibility.IsEligible(facts!)
                || (commanders.Length == 1 && AgentCommanderPairEligibility.IsBackground(facts!)))
            {
                Add(failures, AgentDeckValidationReason.CommanderEligibility, commander.CardId.ToString());
            }
        }

        if (commanders.Length == 2 && known.Count == 2)
        {
            if (!canonicalNames.TryGetValue(commanders[0].CardId, out var firstName) || string.IsNullOrWhiteSpace(firstName)
                || !canonicalNames.TryGetValue(commanders[1].CardId, out var secondName) || string.IsNullOrWhiteSpace(secondName))
            {
                Add(unknowns, AgentDeckValidationReason.CommanderEligibilityUnknown, "Commander names are unavailable.");
            }
            else if (!AgentCommanderPairEligibility.IsCompatible(known[0], firstName, known[1], secondName))
            {
                Add(failures, AgentDeckValidationReason.CommanderPair, $"{firstName} / {secondName}");
            }
        }
    }

    internal static bool IsWithinSealedPool(AgentRunSpec spec, IReadOnlyList<AgentCardQuantity> deck)
    {
        var failures = new List<AgentDeckValidationIssue>();
        CheckPool(spec, Quantities(deck), MainDeckPoolLimits(spec), failures);
        return failures.Count == 0;
    }

    private static void CheckPool(AgentRunSpec spec,
        IReadOnlyDictionary<(Guid CardId, AgentZone Zone), long> quantities,
        IReadOnlyDictionary<(Guid CardId, AgentZone Zone), long>? poolLimits,
        List<AgentDeckValidationIssue> failures)
    {
        if (!Enum.IsDefined(spec.Pool.Mode)
            || (spec.Mode == AgentMode.Trim && spec.Pool.Mode != AgentPoolMode.OriginalOnly)
            || (spec.Mode == AgentMode.Build && spec.Pool.Mode != AgentPoolMode.ApprovedList)
            || (spec.Pool.Mode is AgentPoolMode.AllLegal or AgentPoolMode.ApprovedList && !spec.Pool.ExplicitUserApproval))
        {
            Add(failures, AgentDeckValidationReason.InvalidRunSpec, "Unsupported or unapproved candidate pool.");
        }

        if (spec.Mode is AgentMode.Trim or AgentMode.Tune or AgentMode.Analyze)
        {
            var originalCommanders = Quantities(spec.Pool.OriginalEntries.Where(entry => entry.Zone == AgentZone.CommandZone));
            if (originalCommanders.Count != spec.Commanders.Count
                || originalCommanders.Any(entry => quantities.GetValueOrDefault(entry.Key) != entry.Value))
            {
                Add(failures, AgentDeckValidationReason.CommanderSlots, "Command zone changed from the original sealed deck.");
            }
        }

        foreach (var (key, quantity) in quantities)
        {
            // Commander slots are independent, exact commitments, not candidates in the main-deck pool.
            if (key.Zone == AgentZone.MainDeck && poolLimits is not null && quantity > poolLimits.GetValueOrDefault(key))
            {
                Add(failures, AgentDeckValidationReason.Pool, $"{key.CardId} ({key.Zone})");
            }
        }
    }

    private static void CheckConstraints(AgentRunSpec spec,
        IReadOnlyDictionary<(Guid CardId, AgentZone Zone), long> quantities,
        List<AgentDeckValidationIssue> failures, List<AgentDeckValidationIssue> unknowns, bool requirePackages)
    {
        foreach (var locked in spec.Constraints.LockedCards)
        {
            if (quantities.GetValueOrDefault((locked.CardId, locked.Zone)) != locked.Quantity)
            {
                Add(failures, AgentDeckValidationReason.LockedQuantity, $"{locked.CardId} ({locked.Zone})");
            }
        }

        foreach (var prohibited in spec.Constraints.ProhibitedCards)
        {
            var quantity = quantities.Where(entry => entry.Key.CardId == prohibited).Sum(entry => entry.Value);
            if (quantity > 0)
            {
                failures.Add(new AgentDeckValidationIssue
                {
                    Reason = AgentDeckValidationReason.ProhibitedCard,
                    Detail = prohibited.ToString(),
                    CardId = prohibited,
                    ViolatingQuantity = quantity
                });
            }
        }

        if (!requirePackages)
        {
            return;
        }

        foreach (var package in spec.Constraints.RequiredPackages)
        {
            foreach (var card in package.Cards)
            {
                if (quantities.GetValueOrDefault((card.CardId, card.Zone)) != card.Quantity)
                {
                    Add(failures, AgentDeckValidationReason.RequiredPackage, $"{package.Id}: {card.CardId} ({card.Zone})");
                }
            }

            if (package.RequiredConditions.Count > 0)
            {
                Add(unknowns, AgentDeckValidationReason.RequiredPackageConditions, package.Id);
            }
        }

        foreach (var intent in spec.CardIntents.Where(intent => intent.Required && intent.Authority == AgentAuthority.User
            && !spec.Constraints.RemovableRequiredIntentCards.Contains(intent.CardId)))
        {
            if (!quantities.Keys.Any(key => key.CardId == intent.CardId))
            {
                Add(failures, AgentDeckValidationReason.RequiredIntent, intent.CardId.ToString());
            }
        }
    }

    private void CheckCardLegality(
        IReadOnlyList<DeckEntry> entries, IReadOnlyDictionary<string, Guid> canonicalIdsByName, bool missingCommanderName,
        List<AgentDeckValidationIssue> failures, List<AgentDeckValidationIssue> unknowns)
    {
        if (_legalityCatalog is null)
        {
            Add(unknowns, AgentDeckValidationReason.LegalityUnknown, "Legality lookup is disabled or unavailable.");
            return;
        }

        // Invalid, enormous inputs already fail the count check. Do not overflow the shared compiler's int sums.
        if (entries.Sum(entry => (long)entry.Quantity) > int.MaxValue)
        {
            Add(failures, AgentDeckValidationReason.CardCount, "Deck quantity exceeds the supported count range.");
            return;
        }

        var diagnostics = new List<ModularDeckDiagnostic>();
        var commandZone = entries.Where(DeckCommanderResolver.IsCommanderEntry).ToArray();
        var factsByName = entries.Select(entry => entry.NormalizedName).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(name => name, _legalityCatalog.GetFacts, StringComparer.OrdinalIgnoreCase);
        new ModularDeckCompiler(new LegalitySnapshot(factsByName)).AddLegalityDiagnostics(entries, commandZone, diagnostics);
        if (missingCommanderName)
        {
            Add(unknowns, AgentDeckValidationReason.ColorIdentityUnknown, "A commander name is unresolved.");
        }

        foreach (var diagnostic in diagnostics)
        {
            foreach (var identifier in diagnostic.AffectedIdentifiers)
            {
                switch (diagnostic.Rule)
                {
                    case ModularDeckDiagnosticRule.UnverifiableCardFacts:
                        Add(unknowns, AgentDeckValidationReason.LegalityUnknown, identifier);
                        break;
                    case ModularDeckDiagnosticRule.ColorIdentityUnchecked:
                        Add(unknowns, AgentDeckValidationReason.ColorIdentityUnknown, identifier);
                        break;
                    case ModularDeckDiagnosticRule.BannedCard:
                        Add(failures, AgentDeckValidationReason.BannedCard, identifier, canonicalIdsByName[identifier]);
                        break;
                    case ModularDeckDiagnosticRule.Singleton:
                        var card = entries.First(entry => string.Equals(entry.Name, identifier, StringComparison.OrdinalIgnoreCase)
                            && !DeckCommanderResolver.IsCommanderEntry(entry));
                        var facts = factsByName[card.NormalizedName];
                        var limit = facts?.IsSingletonExempt == true ? facts.MaxCopies : 1;
                        failures.Add(new AgentDeckValidationIssue
                        {
                            Reason = AgentDeckValidationReason.CopyLimit,
                            Detail = identifier,
                            CardId = canonicalIdsByName[identifier],
                            ViolatingQuantity = limit is { } max && card.Quantity > max ? card.Quantity - (long)max : null
                        });
                        break;
                    case ModularDeckDiagnosticRule.ColorIdentity when !missingCommanderName:
                        Add(failures, AgentDeckValidationReason.ColorIdentity, identifier, canonicalIdsByName[identifier]);
                        break;
                }
            }
        }
    }

    private sealed class LegalitySnapshot(IReadOnlyDictionary<string, ModularCardLegalityFacts?> facts)
        : IModularCardLegalityCatalog
    {
        public ModularCardLegalityFacts? GetFacts(string normalizedCardName) => facts.GetValueOrDefault(normalizedCardName);
    }

    private static Dictionary<(Guid CardId, AgentZone Zone), long> Quantities(IEnumerable<AgentCardQuantity> entries) =>
        entries.GroupBy(entry => (entry.CardId, entry.Zone))
            .ToDictionary(group => group.Key, group => group.Sum(entry => (long)entry.Quantity));

    private static void Add(
        List<AgentDeckValidationIssue> issues, AgentDeckValidationReason reason, string detail, Guid? cardId = null)
    {
        var issue = new AgentDeckValidationIssue { Reason = reason, Detail = detail, CardId = cardId };
        if (!issues.Contains(issue))
        {
            issues.Add(issue);
        }
    }
}
