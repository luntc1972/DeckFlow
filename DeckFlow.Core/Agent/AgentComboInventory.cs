using System.Text.RegularExpressions;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Normalization;

namespace DeckFlow.Core.Agent;

/// <summary>A bounded view of combo paths from a single deck observation and the user's seal.</summary>
public sealed record AgentComboInventory
{
    private const RegexOptions ResultOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>Source-observed present paths.</summary>
    public IReadOnlyList<AgentComboPath> Included { get; init; } = [];

    /// <summary>Source-observed paths with missing pieces.</summary>
    public IReadOnlyList<AgentComboPath> AlmostIncluded { get; init; } = [];

    /// <summary>Sealed packages confirmed by the user.</summary>
    public IReadOnlyList<AgentComboPath> UserConfirmed { get; init; } = [];

    /// <summary>Proposed paths without independent verification.</summary>
    public IReadOnlyList<AgentComboPath> ModelHypotheses { get; init; } = [];

    /// <summary>Coverage of the source evidence for the requested scope.</summary>
    public AgentEvidenceStatus SourceStatus { get; init; } = AgentEvidenceStatus.Unavailable;

    /// <summary>Per-list coverage, when supplied by Spellbook.</summary>
    public SpellbookResultTruncation? Truncation { get; init; }

    /// <summary>Whether an absence claim is known within the observed source's scope.</summary>
    public bool AbsenceKnown { get; init; }

    /// <summary>Whether the provider submission matches the bound deck revision.</summary>
    public bool MatchesDeckRevision { get; init; }

    /// <summary>IDs of sealed packages or hard goals that cannot be considered preserved.</summary>
    public IReadOnlyList<string> RequiredPackageBlockers { get; init; } = [];

    /// <summary>Projects bounded Spellbook rows. Source provenance is carried by the containing evidence envelope.</summary>
    public static AgentComboInventory Build<T>(
        AgentEvidence<T> evidence,
        AgentRunSpec spec,
        IReadOnlyList<AgentCardQuantity> deck,
        IReadOnlyList<AgentComboPath> included,
        IReadOnlyList<AgentComboPath> almostIncluded,
        SpellbookResultTruncation? truncation = null,
        IReadOnlyList<AgentComboPath>? modelHypotheses = null,
        bool matchesDeckRevision = true)
    {
        var sourceAvailable = evidence.Provider == AgentProvider.Spellbook
            && evidence.Freshness == AgentEvidenceFreshness.Fresh
            && evidence.Status is AgentEvidenceStatus.Available or AgentEvidenceStatus.NoData or AgentEvidenceStatus.Partial;
        AgentComboPath[] present = sourceAvailable
            ? included.Select((path, index) => Classify(path, index, true, spec.Commanders)).ToArray()
            : [];
        AgentComboPath[] incomplete = sourceAvailable
            ? almostIncluded.Select((path, index) => Classify(path, index, false, spec.Commanders)).ToArray()
            : [];
        var sourcePaths = present.Concat(incomplete).ToArray();
        var inventory = new AgentComboInventory
        {
            Included = present.Select(path => LinkAlternatives(path, sourcePaths)).ToArray(),
            AlmostIncluded = incomplete.Select(path => LinkAlternatives(path, sourcePaths)).ToArray(),
            UserConfirmed = spec.Constraints.RequiredPackages.Where(package => !package.RequiresSpellbookEvidence)
                .Select(package => FromUser(package, deck)).ToArray(),
            ModelHypotheses = (modelHypotheses ?? []).Select(path => path with
            {
                Authority = AgentAuthority.Model,
                IsVerified = false,
                Outcome = AgentComboOutcome.OtherOrUnknown,
                WinOutlets = [],
            }).ToArray(),
            SourceStatus = evidence.Status,
            MatchesDeckRevision = matchesDeckRevision,
            Truncation = truncation,
            AbsenceKnown = sourceAvailable && evidence.CanAssessRequiredGoal()
                && truncation is { IncludedTruncated: false, AlmostTruncated: false },
        };
        return inventory with { RequiredPackageBlockers = GetRequiredPackageBlockers(spec, deck, inventory) };
    }

    /// <summary>Assesses the known paths affected by reducing the specified card's quantity.</summary>
    public AgentComboRemovalImpact AssessRemoval(Guid cardId, IReadOnlyList<AgentCardQuantity> proposedDeck)
    {
        var affected = Included.Concat(AlmostIncluded).Concat(UserConfirmed).Where(path => path.Pieces.Any(
            piece => !piece.IsMissing && piece.CardId == cardId && PresentZone(proposedDeck, piece) is null)).ToArray();

        // Why: Only a concrete variant with a shared source group and the same results can stand in for a path.
        var alternatives = Included.Concat(AlmostIncluded).Where(candidate =>
                candidate.Pieces.Count > 0 && !candidate.HasTemplateDependencies
                && affected.Any(path => path.AlternativePathIds.Contains(candidate.Id, StringComparer.Ordinal))
                && candidate.Pieces.All(piece => piece.Quantity is > 0 && PresentZone(proposedDeck, piece) is not null))
            .Select(candidate => candidate with
            {
                IsVerified = true,
                Pieces = candidate.Pieces.Select(piece => piece with
                {
                    IsMissing = false,
                    DeckZone = PresentZone(proposedDeck, piece),
                }).ToArray(),
            }).ToArray();

        return new AgentComboRemovalImpact
        {
            AffectedPaths = affected,
            VerifiedAlternatives = alternatives,
            SharedBottleneck = affected.Where((path, index) => affected.Skip(index + 1).Any(other =>
                !path.Groups.Intersect(other.Groups, StringComparer.Ordinal).Any())).Any(),
            AbsenceKnown = AbsenceKnown && Included.Concat(AlmostIncluded).All(path =>
                !path.HasTemplateDependencies && path.Pieces.All(piece => piece.IsMissing
                    || (piece.CardId.HasValue && (piece.CardId != cardId || piece.Quantity.HasValue
                        || PresentZone(proposedDeck, piece) is null)))),
        };
    }

    /// <summary>Validates a proposed deck containing a missing piece from an observed path.</summary>
    public AgentRunStoreResult<AgentDeckValidationResult> ValidateMissingPiece(
        Guid cardId,
        AgentRunSpec spec,
        IReadOnlyList<AgentCardQuantity> proposedDeck,
        IReadOnlyDictionary<Guid, string> canonicalNames,
        AgentDeckValidator validator,
        bool requireComplete = true)
    {
        if (!canonicalNames.TryGetValue(cardId, out var name)
            || !AlmostIncluded.Any(path => path.MissingPieces.Any(piece =>
                (piece.CardId == cardId || (piece.CardId is null && piece.Name is { } missingName
                    && CardNormalizer.Normalize(missingName) == CardNormalizer.Normalize(name)))
                && proposedDeck.Any(entry => entry.CardId == cardId && entry.Quantity >= (piece.Quantity ?? 1)))))
        {
            return AgentRunStoreResult<AgentDeckValidationResult>.Failure(AgentErrorCode.InvalidRunInput);
        }

        return AgentRunStoreResult<AgentDeckValidationResult>.Success(
            validator.Validate(spec, proposedDeck, canonicalNames, requireComplete));
    }

    internal static IReadOnlyList<string> GetRequiredPackageBlockers(
        AgentRunSpec spec,
        IReadOnlyList<AgentCardQuantity> deck,
        AgentComboInventory? inventory)
    {
        var required = spec.Constraints.RequiredPackages;
        var blockers = required.Where(package =>
                !HasRequiredCards(deck, package)
                || package.RequiredConditions.Count > 0
                || (package.RequiresSpellbookEvidence && (inventory is not { MatchesDeckRevision: true }
                    || !inventory.Included.Any(path => Witnesses(path, package)))))
            .Select(package => package.Id);
        var undefinedGoals = spec.Goals.Where(goal => goal.IsHard && goal.Kind == AgentGoalKind.RequiredPackage
                && !required.Any(package => string.Equals(package.Id, goal.Subject, StringComparison.Ordinal)))
            .Select(goal => goal.Subject ?? string.Empty);
        return blockers.Concat(undefinedGoals).Distinct(StringComparer.Ordinal).ToArray();
    }

    internal static bool HasRequiredCards(IReadOnlyList<AgentCardQuantity> deck, AgentRequiredPackage package) =>
        package.Cards.Count > 0 && package.Cards.All(card =>
            deck.Where(entry => entry.CardId == card.CardId && entry.Zone == card.Zone)
                .Sum(entry => (long)entry.Quantity) == card.Quantity);

    private static AgentComboPath FromUser(AgentRequiredPackage package, IReadOnlyList<AgentCardQuantity> deck) =>
        new()
        {
            Id = package.Id,
            Authority = AgentAuthority.User,
            IsVerified = HasRequiredCards(deck, package) && package.RequiredConditions.Count == 0,
            UserConfirmedConditions = package.RequiredConditions,
            Pieces = package.Cards.Select(card => new AgentComboPiece
            {
                CardId = card.CardId,
                Quantity = card.Quantity,
                DeckZone = card.Zone,
                IsMissing = !deck.Any(entry => entry.CardId == card.CardId && entry.Zone == card.Zone
                    && entry.Quantity >= card.Quantity),
            }).ToArray(),
        };

    private static bool Witnesses(AgentComboPath path, AgentRequiredPackage package) =>
        path.Authority == AgentAuthority.Source && path.IsVerified && !path.HasTemplateDependencies
        && path.Pieces.Count == package.Cards.Count
        && path.Pieces.All(piece => !piece.IsMissing && (piece.MustBeCommander != true || piece.DeckZone == AgentZone.CommandZone)
            && package.Cards.Any(card =>
            card.CardId == piece.CardId && card.Zone == piece.DeckZone && card.Quantity == piece.Quantity))
        && package.Cards.All(card => path.Pieces.Any(piece => card.CardId == piece.CardId && card.Zone == piece.DeckZone));

    private static AgentZone? PresentZone(IReadOnlyList<AgentCardQuantity> deck, AgentComboPiece piece) =>
        deck.Where(entry => entry.CardId == piece.CardId && (piece.DeckZone is null || entry.Zone == piece.DeckZone)
                && (piece.MustBeCommander != true || entry.Zone == AgentZone.CommandZone))
            .GroupBy(entry => entry.Zone)
            .Where(group => group.Sum(entry => (long)entry.Quantity) >= (piece.Quantity ?? 1))
            .Select(group => (AgentZone?)group.Key).FirstOrDefault();

    private static AgentComboPath LinkAlternatives(AgentComboPath path, IReadOnlyList<AgentComboPath> routes) =>
        path with
        {
            AlternativePathIds = routes.Where(candidate =>
                    candidate.Id != path.Id && candidate.Groups.Intersect(path.Groups, StringComparer.Ordinal).Any()
                    && candidate.Results.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(path.Results))
                .Select(candidate => candidate.Id).Distinct(StringComparer.Ordinal).ToArray(),
        };

    private static AgentComboPath Classify(
        AgentComboPath path,
        int index,
        bool included,
        IReadOnlyList<AgentCommanderSlot> commanders)
    {
        var outlets = path.Results.Where(result => Regex.IsMatch(result.Trim(),
            @"^(?:(?:you )?win the game(?: (?:at|on|during|if|with|using) .+)?"
            + @"|(?:each|all) opponents? loses? the game|(?:mill|deck) (?:each|all) opponents?"
            + @"|infinite (?:damage|mill|life loss)(?: (?:to|of|for) (?:each|all|your) opponents?)?)\.?$",
            ResultOptions)).ToArray();
        var resourceOnly = path.Results.Count > 0 && path.Results.All(result => Regex.IsMatch(result.Trim(),
            @"^(?:near-)?infinite (?:(?:\S+ )*mana|storm(?: count)?|untaps?(?: (?:of|for|on) .+)?"
            + @"|(?:\S+ )*tokens?|(?:\S+ )*life|(?:\S+ )*card draw)\.?$",
            ResultOptions | RegexOptions.NonBacktracking));
        return path with
        {
            Id = string.IsNullOrWhiteSpace(path.Id) ? $"{(included ? "included" : "almost")}:{index + 1}" : path.Id,
            Authority = AgentAuthority.Source,
            Pieces = path.Pieces.Select(piece => piece.CardId is { } id && commanders.Any(slot => slot.CardId == id)
                ? piece with { DeckZone = AgentZone.CommandZone }
                : piece).ToArray(),
            IsVerified = included && path.Pieces.Count > 0 && path.Pieces.All(piece => !piece.IsMissing),
            WinOutlets = outlets,
            Outcome = outlets.Length > 0 ? AgentComboOutcome.WinOutcome
                : resourceOnly ? AgentComboOutcome.ResourceOnly : AgentComboOutcome.OtherOrUnknown,
        };
    }
}
