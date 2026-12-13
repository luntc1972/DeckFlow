using DeckFlow.Core.Knowledge;

namespace DeckFlow.Core.Agent;

public sealed partial class AgentDeckValidator
{
    private static AgentRevisionFeasibility CheckFeasibility(
        AgentRunSpec spec,
        IReadOnlyDictionary<(Guid CardId, AgentZone Zone), long> quantities,
        IReadOnlyDictionary<(Guid CardId, AgentZone Zone), long>? poolLimits,
        IReadOnlyList<AgentDeckValidationIssue> failures,
        AgentGameChangerCapResult? cap,
        IReadOnlyDictionary<Guid, bool>? classifiedCards,
        long count)
    {
        var locked = RequiredQuantities(spec.Constraints.LockedCards);
        var required = RequiredQuantities(spec.Constraints.RequiredPackages.SelectMany(package => package.Cards));
        var cardIssues = failures.Where(issue => issue.CardId.HasValue).ToLookup(issue => issue.CardId!.Value);
        var commandersMatchSeal = !failures.Any(issue => issue.Reason == AgentDeckValidationReason.CommanderSlots);
        var conflicts = new List<AgentDeckValidationIssue>();
        var restrictions = new HashSet<AgentDeckValidationReason>();
        long mandatory = 0;
        long remainingGameChangers = 0;
        foreach (var (key, quantity) in quantities.Where(entry => entry.Value > 0))
        {
            var poolLimit = key.Zone == AgentZone.MainDeck && poolLimits is not null
                ? Math.Max(0, poolLimits.GetValueOrDefault(key)) : quantity;
            var removals = Math.Max(0, quantity - poolLimit);
            var strongestRestrictions = new List<AgentDeckValidationReason>();
            if (removals > 0)
            {
                strongestRestrictions.Add(AgentDeckValidationReason.Pool);
            }
            foreach (var issue in cardIssues[key.CardId])
            {
                var violating = issue.Reason switch
                {
                    AgentDeckValidationReason.BannedCard or AgentDeckValidationReason.ProhibitedCard => quantity,
                    AgentDeckValidationReason.ColorIdentity when commandersMatchSeal => quantity,
                    AgentDeckValidationReason.CopyLimit when key.Zone == AgentZone.MainDeck => issue.ViolatingQuantity ?? 0,
                    _ => 0
                };
                if (violating > 0)
                {
                    restrictions.Add(issue.Reason);
                    if (violating > removals)
                    {
                        removals = violating;
                        strongestRestrictions.Clear();
                    }

                    if (violating == removals)
                    {
                        strongestRestrictions.Add(issue.Reason);
                    }
                }
            }

            if (poolLimit < quantity)
            {
                restrictions.Add(AgentDeckValidationReason.Pool);
            }

            var remaining = quantity - removals;
            mandatory += removals;
            if (classifiedCards?.GetValueOrDefault(key.CardId) == true)
            {
                remainingGameChangers += remaining;
            }

            if (removals > 0)
            {
                CheckProtectedCopies(AgentDeckValidationReason.LockedQuantity, locked.GetValueOrDefault(key));
                CheckProtectedCopies(AgentDeckValidationReason.RequiredPackage, required.GetValueOrDefault(key));
            }

            void CheckProtectedCopies(AgentDeckValidationReason protection, long protectedQuantity)
            {
                if (protectedQuantity <= remaining)
                {
                    return;
                }

                conflicts.Add(new AgentDeckValidationIssue
                {
                    Reason = protection,
                    CardId = key.CardId,
                    ViolatingQuantity = Math.Min(quantity, protectedQuantity) - remaining,
                    Detail = FormattableString.Invariant(
                        $"{string.Join(", ", strongestRestrictions)} permit only {remaining} copies of {key.CardId} ({key.Zone}); {protectedQuantity} are protected.")
                });
            }
        }

        var remainingExcess = cap is not null && classifiedCards is not null
            ? Math.Max(0, remainingGameChangers - cap.Cap) : 0;
        if (cap is { RequiredGameChangerQuantity: { } protectedGameChangers } && protectedGameChangers > cap.Cap)
        {
            Add(conflicts, AgentDeckValidationReason.RequiredGameChangersExceedCap,
                FormattableString.Invariant(
                    $"{AgentDeckValidationReason.GameChangerCap} is {cap.Cap}, but merged locks and required packages protect {protectedGameChangers} Game Changers."));
        }

        var lockedQuantity = locked.Values.Sum();
        if (lockedQuantity > DeckLegality.CommanderDeckSize)
        {
            Add(conflicts, AgentDeckValidationReason.LockedQuantity,
                FormattableString.Invariant($"Locks require {lockedQuantity} cards for a {DeckLegality.CommanderDeckSize}-card deck."));
        }

        if (poolLimits is not null)
        {
            // Commanders fill their sealed slots independently of the main-deck pool.
            var permitted = spec.Commanders.Count + poolLimits.Values.Sum(quantity => Math.Max(0, quantity));
            if (permitted < DeckLegality.CommanderDeckSize)
            {
                Add(conflicts, AgentDeckValidationReason.Pool,
                    FormattableString.Invariant($"The sealed pool and commander slots permit {permitted} cards for a {DeckLegality.CommanderDeckSize}-card deck."));
            }
        }

        var minimum = mandatory + remainingExcess;
        if (IsRemovalsOnly(spec) && count - minimum < DeckLegality.CommanderDeckSize)
        {
            if (remainingExcess > 0)
            {
                restrictions.Add(AgentDeckValidationReason.GameChangerCap);
            }

            var rules = restrictions.Count == 0 ? "" : $" The restrictions are {string.Join(", ", restrictions.Order())}.";
            Add(conflicts, AgentDeckValidationReason.CardCount,
                FormattableString.Invariant(
                    $"Removals-only rules leave at most {count - minimum} cards. The minimum removal count is {minimum}, and the deck needs {DeckLegality.CommanderDeckSize} cards.{rules}"));
        }

        return new AgentRevisionFeasibility
        {
            MandatoryRemovals = mandatory,
            RemainingGameChangerExcess = remainingExcess,
            MinimumRequiredRemovals = minimum,
            Conflicts = conflicts.AsReadOnly()
        };
    }

    private static Dictionary<(Guid CardId, AgentZone Zone), long> RequiredQuantities(IEnumerable<AgentCardQuantity> cards) =>
        cards.GroupBy(card => (card.CardId, card.Zone)).ToDictionary(group => group.Key, group => (long)group.Max(card => card.Quantity));

    private static bool IsRemovalsOnly(AgentRunSpec spec) => spec.Mode == AgentMode.Trim || spec.Pool.RemovalsOnly;

    private static Dictionary<(Guid CardId, AgentZone Zone), long>? MainDeckPoolLimits(AgentRunSpec spec)
    {
        if (spec.Pool.Mode == AgentPoolMode.AllLegal)
        {
            return IsRemovalsOnly(spec)
                ? Quantities(spec.Pool.OriginalEntries.Where(entry => entry.Zone == AgentZone.MainDeck))
                : null;
        }

        var permitted = Quantities(spec.Pool.Entries.Where(entry => entry.Zone == AgentZone.MainDeck));
        if (!IsRemovalsOnly(spec))
        {
            return permitted;
        }

        var original = Quantities(spec.Pool.OriginalEntries.Where(entry => entry.Zone == AgentZone.MainDeck));
        return permitted.ToDictionary(entry => entry.Key, entry => Math.Min(entry.Value, original.GetValueOrDefault(entry.Key)));
    }
}
