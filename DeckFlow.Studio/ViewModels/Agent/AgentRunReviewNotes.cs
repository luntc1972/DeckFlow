using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.ViewModels.Agent;

/// <summary>Provides the ordered review notes for a run before initialization.</summary>
internal static class AgentRunReviewNotes
{
    /// <summary>Lists notices to review before initializing a run.</summary>
    /// <param name="spec">The run specification.</param>
    /// <param name="budget">The run budget.</param>
    /// <param name="hasKeyFile">Whether an API key file is configured.</param>
    /// <param name="hasPrivateDir">Whether the agent private directory is configured.</param>
    internal static IEnumerable<string> GetLines(AgentWorkbenchRunSpec spec, AgentBudget budget, bool hasKeyFile, bool hasPrivateDir = true)
    {
        if (spec.Goals.Count == 0)
        {
            yield return "This run has no goals. Proposals will not be measured against any goal.";
        }

        yield return "You cannot raise the budget or the deadline after initialization. The clock starts when you select Initialize run.";

        if (!hasPrivateDir)
        {
            yield return "Set AgentWorkbench:AgentPrivateDir and restart Studio before initializing. The launch command needs this folder, and you cannot extend the run deadline.";
        }

        if (budget.Observations == 0)
        {
            yield return "Observations is 0. Goals are not measured.";
        }

        if (budget.Proposals == 0)
        {
            yield return "Proposals is 0. No proposal can be created or imported.";
        }

        if (budget.AcceptedRevisions == 0)
        {
            yield return "Accepted revisions is 0. No proposal can be accepted.";
        }

        if (budget.Observations == 0 || budget.Proposals == 0 || budget.AcceptedRevisions == 0)
        {
            yield return "With any limit at 0, observing, card discovery, revision comparison and agent rollback are blocked.";
        }

        if (budget.Proposals == 0 && budget.AcceptedRevisions == 0)
        {
            yield return "The run will start as Budget exhausted.";
        }

        if (!AgentRunAuthorization.AllowsSpellbookObservation(spec.Providers))
        {
            yield return "Cut Lab, mana base, analysis, comparison, bracket and combo lookup need the Card name permission for both Spellbook and Scryfall. Without both, the agent's requests for them will be refused in this run.";
        }

        // Why: The CLI's discovery check in AgentObservationSession.AllowsCommanderNames accepts either name permission.
        if (!AgentRunAuthorization.AllowsProviderData(spec.Providers, AgentProvider.Scryfall, AgentProviderData.CommanderName)
            && !AgentRunAuthorization.AllowsProviderData(spec.Providers, AgentProvider.Scryfall, AgentProviderData.CardName))
        {
            yield return "Card discovery needs the Card name or Commander name permission for Scryfall. Without one, the agent's card discovery requests will be refused in this run.";
        }

        if (hasKeyFile)
        {
            yield return "Initialize may send this deck's card names to the DeckFlow API to find card categories.";
        }
    }
}
