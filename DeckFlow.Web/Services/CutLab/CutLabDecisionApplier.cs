using DeckFlow.Web.Models.Api;
using DeckFlow.Web.Models.CutLab;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Pure immutable decision-application rules shared by the JSON and no-JS Cut Lab flows.</summary>
public static class CutLabDecisionApplier
{
    /// <summary>Determines whether a decision other than restore or undo targets a locked pool card.</summary>
    /// <param name="state">Current working-session state.</param>
    /// <param name="cardName">Card receiving the decision.</param>
    /// <param name="action">Requested decision action.</param>
    /// <returns>True when the decision must be rejected because the card is locked.</returns>
    public static bool IsLockedDecision(CutLabState state, string cardName, CutLabDecideAction action)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(cardName);

        // Why: restore and undo must remain available even when a card is later locked.
        return action is not CutLabDecideAction.Restore and not CutLabDecideAction.Undo
            && state.Pool.Any(card => card.IsLocked && string.Equals(card.Name, cardName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Builds the shared message for a rejected locked-card decision.</summary>
    /// <param name="cardName">Locked card receiving the attempted decision.</param>
    /// <returns>User-readable guidance for unlocking the card.</returns>
    public static string GetLockedDecisionMessage(string cardName)
        => $"{cardName} is locked. Unlock it before deciding.";

    /// <summary>Applies one Cut Lab decision while preserving pool immutability and commander locks.</summary>
    /// <param name="state">Current working-session state.</param>
    /// <param name="cardName">Card receiving the decision.</param>
    /// <param name="action">Decision action to apply.</param>
    /// <param name="roundKey">Stable round key to persist on appended decisions.</param>
    /// <param name="checkedCommanderThemesAvailable">Theme availability known for this decision, or null when unknown.</param>
    /// <returns>A new state reflecting the decision.</returns>
    public static CutLabState Apply(CutLabState state, string cardName, CutLabDecideAction action, string roundKey, bool? checkedCommanderThemesAvailable = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(cardName);
        ArgumentException.ThrowIfNullOrWhiteSpace(roundKey);

        if (action == CutLabDecideAction.Restore)
        {
            return Restore(state, cardName);
        }

        if (action == CutLabDecideAction.Undo)
        {
            return Undo(state, cardName);
        }

        if (IsLockedDecision(state, cardName, action))
        {
            return CutLabLockRules.EnforceCommanderLock(state);
        }

        CutLabDecisionKind kind = action switch
        {
            CutLabDecideAction.Accept => CutLabDecisionKind.Accepted,
            CutLabDecideAction.Reject => CutLabDecisionKind.Rejected,
            CutLabDecideAction.Defer => CutLabDecisionKind.Deferred,
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unsupported Cut Lab decision action."),
        };

        if (action == CutLabDecideAction.Accept)
        {
            IReadOnlyList<CutLabPoolCard> workingList = CutLabWorkingList.Derive(state.Pool, state.Decisions, state.QuantityAdjustments);
            int remaining = workingList.Sum(card => card.Quantity) - 100;
            CutLabPoolCard? workingCard = workingList.FirstOrDefault(card => string.Equals(card.Name, cardName, StringComparison.OrdinalIgnoreCase));
            if (workingCard is not null && workingCard.Quantity > remaining)
            {
                // Why: accepts remove whole working-list entries, so stale/manual requests must not overshoot 100.
                return state;
            }
        }

        CutLabDecision decision = new()
        {
            CardName = cardName,
            Kind = kind,
            Round = roundKey,
            CheckedCommanderThemesAvailable = checkedCommanderThemesAvailable,
            Ordinal = NextOrdinal(state.Decisions),
        };

        return CutLabLockRules.EnforceCommanderLock(state with
        {
            Decisions = state.Decisions.Concat([decision]).ToArray(),
        });
    }

    /// <summary>Returns the latest recorded round for the card, or round 1 when none exists.</summary>
    /// <param name="state">Current working-session state.</param>
    /// <param name="cardName">Card to inspect.</param>
    /// <returns>The latest decision round for the card, or <see cref="CutLabCutRoundEngine.Round1Key"/>.</returns>
    public static string LatestRoundForCard(CutLabState state, string cardName)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(cardName);

        return CutLabWorkingList.LatestDecisionsByCard(state.Decisions).TryGetValue(cardName, out CutLabDecision? decision)
            ? decision.Round
            : CutLabCutRoundEngine.Round1Key;
    }

    /// <summary>Removes rejected or deferred decisions in rounds 1 through 4 and second-pass rejections while keeping accepted cuts intact.</summary>
    /// <param name="state">Current working-session state.</param>
    /// <returns>A new state with only restartable non-cut decisions removed.</returns>
    public static CutLabState RestartRounds(CutLabState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        string[] restartableRounds =
        [
            CutLabCutRoundEngine.Round1Key,
            CutLabCutRoundEngine.Round2Key,
            CutLabCutRoundEngine.Round3Key,
            CutLabCutRoundEngine.InfrastructureKey,
        ];

        bool IsRestartable(CutLabDecision decision)
            => (restartableRounds.Contains(decision.Round, StringComparer.OrdinalIgnoreCase)
                && (decision.Kind == CutLabDecisionKind.Rejected || decision.Kind == CutLabDecisionKind.Deferred))
                || (decision.Kind == CutLabDecisionKind.Rejected
                    && (string.Equals(decision.Round, CutLabCutRoundEngine.SecondPassDeferredKey, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(decision.Round, CutLabCutRoundEngine.SecondPassRejectedKey, StringComparison.OrdinalIgnoreCase)));

        IReadOnlyList<CutLabDecision> remainingDecisions = state.Decisions
            .Where(decision => !IsRestartable(decision))
            .ToArray();

        return CutLabLockRules.EnforceCommanderLock(state with
        {
            Decisions = remainingDecisions,
        });
    }

    private static CutLabState Restore(CutLabState state, string cardName)
    {
        IReadOnlyList<CutLabDecision> remainingDecisions = state.Decisions
            .Where(decision => !string.Equals(decision.CardName, cardName, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        return CutLabLockRules.EnforceCommanderLock(state with
        {
            Decisions = remainingDecisions,
        });
    }

    private static CutLabState Undo(CutLabState state, string cardName)
    {
        CutLabDecision? latestDecision = state.Decisions
            .Where(decision => string.Equals(decision.CardName, cardName, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(decision => decision.Ordinal)
            .FirstOrDefault();

        if (latestDecision is null
            || latestDecision.Kind is not (CutLabDecisionKind.Rejected or CutLabDecisionKind.Deferred))
        {
            return state;
        }

        return CutLabLockRules.EnforceCommanderLock(state with
        {
            Decisions = state.Decisions.Where(decision => !ReferenceEquals(decision, latestDecision)).ToArray(),
        });
    }

    private static int NextOrdinal(IReadOnlyList<CutLabDecision> decisions)
        => decisions.Count == 0 ? 1 : decisions.Max(decision => decision.Ordinal) + 1;
}
