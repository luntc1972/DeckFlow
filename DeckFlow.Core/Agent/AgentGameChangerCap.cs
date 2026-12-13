using System.Globalization;
using DeckFlow.Core.Bracket;

namespace DeckFlow.Core.Agent;

/// <summary>Evaluates the sealed Game Changer restriction independently of Commander bracket classification.</summary>
public static class AgentGameChangerCap
{
    /// <summary>Returns the cap result, or null when the run has no cap.</summary>
    /// <param name="spec">The sealed run specification.</param>
    /// <param name="snapshot">The current shipped catalog and its provenance from the same load.</param>
    /// <param name="deck">Deck entries with canonical card IDs and quantities.</param>
    /// <param name="canonicalNames">Resolved full card names keyed by canonical ID.</param>
    public static AgentGameChangerCapResult? Evaluate(
        AgentRunSpec spec,
        GameChangerCatalogSnapshot? snapshot,
        IReadOnlyList<AgentCardQuantity> deck,
        IReadOnlyDictionary<Guid, string> canonicalNames) =>
        Evaluate(spec, snapshot, deck, canonicalNames, out _);

    internal static AgentGameChangerCapResult? Evaluate(
        AgentRunSpec spec,
        GameChangerCatalogSnapshot? snapshot,
        IReadOnlyList<AgentCardQuantity> deck,
        IReadOnlyDictionary<Guid, string> canonicalNames,
        out IReadOnlyDictionary<Guid, bool>? classifiedCards)
    {
        classifiedCards = null;
        if (spec.Constraints.GameChangerCap is not { } cap)
        {
            return null;
        }

        var result = new AgentGameChangerCapResult { Cap = cap, Status = AgentGameChangerCapStatus.Unknown };
        if (cap < 0 || spec.ToolSettings.GameChangerCatalogSha256 is not { } sealedDigest
            || spec.ToolSettings.GameChangerCatalogEffectiveDate is not { } sealedDate)
        {
            return result with { Diagnostic = "The run has no valid Game Changer cap and catalog seal." };
        }
        if (!IsUsable(snapshot) || snapshot is null)
        {
            return result with { Diagnostic = "The shipped Game Changer catalog is unavailable or unreadable." };
        }
        if (!string.Equals(sealedDigest, snapshot.Sha256, StringComparison.Ordinal))
        {
            return result with
            {
                Diagnostic = $"Game Changer catalog digest changed. Sealed {sealedDigest}; current {snapshot.Sha256}."
            };
        }
        if (!string.Equals(sealedDate, FormatDate(snapshot.EffectiveDate), StringComparison.Ordinal))
        {
            return result with { Diagnostic = "The Game Changer catalog effective date differs from the seal." };
        }

        var catalogNames = snapshot.Catalog.GameChangers.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var required = spec.Constraints.LockedCards
            .Concat(spec.Constraints.RequiredPackages.SelectMany(package => package.Cards))
            .GroupBy(entry => (entry.CardId, entry.Zone))
            .Select(group => group.MaxBy(entry => entry.Quantity)!)
            .ToArray();
        var identities = new Dictionary<Guid, bool>();
        Guid? unresolved = null;
        foreach (var cardId in deck.Concat(required).Select(entry => entry.CardId).Distinct().Order())
        {
            if (cardId == Guid.Empty || !canonicalNames.TryGetValue(cardId, out var name) || string.IsNullOrWhiteSpace(name))
            {
                unresolved ??= cardId;
                continue;
            }
            identities.Add(cardId, catalogNames.Contains(name));
        }

        classifiedCards = identities;

        // The known subtotal can already prove infeasibility even when another required card is unresolved.
        var requiredQuantity = required.Where(entry => identities.GetValueOrDefault(entry.CardId))
            .Sum(entry => (long)entry.Quantity);
        result = result with { RequiredGameChangerQuantity = requiredQuantity };
        if (unresolved is { } unknownCard)
        {
            return result with { Diagnostic = $"Game Changer classification requires a resolved identity for card {unknownCard}." };
        }

        var counted = deck.Where(entry => identities[entry.CardId])
            .GroupBy(entry => entry.CardId)
            .OrderBy(group => group.Key)
            .Select(group => new AgentGameChangerOffender
            {
                CardId = group.Key,
                Quantity = group.Sum(entry => (long)entry.Quantity)
            })
            .ToArray();
        var quantity = counted.Sum(entry => entry.Quantity);
        if (quantity <= cap)
        {
            return result with { Status = AgentGameChangerCapStatus.Pass, GameChangerQuantity = quantity };
        }

        return result with
        {
            Status = AgentGameChangerCapStatus.Fail,
            GameChangerQuantity = quantity,
            Offenders = Array.AsReadOnly(counted),
            Diagnostic = FormattableString.Invariant($"The deck has {quantity} Game Changers against a cap of {cap}.")
        };
    }

    internal static bool IsUsable(GameChangerCatalogSnapshot? snapshot) =>
        snapshot is { EffectiveDate: var date, Sha256: { Length: 64 } digest, Catalog.GameChangers: { } names }
        && date != default && date == snapshot.Catalog.EffectiveDate
        && digest.All(Uri.IsHexDigit)
        && names.All(name => !string.IsNullOrWhiteSpace(name));

    internal static string FormatDate(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
