using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.ViewModels.Agent;

/// <summary>Provides the ordered review notes for a run before initialization.</summary>
internal static class AgentRunReviewNotes
{
    internal static IEnumerable<string> GetLines(AgentWorkbenchRunSpec spec, AgentBudget budget, bool hasKeyFile)
    {
        if (spec.Goals.Count == 0)
        {
            yield return "This run has no goals. Proposals will not be measured against any goal.";
        }

        yield return "You cannot raise the budget or the deadline after initialization. The clock starts when you select Initialize run.";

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

        if (hasKeyFile)
        {
            yield return "Initialize may send this deck's card names to the DeckFlow API to find card categories.";
        }
    }
}
