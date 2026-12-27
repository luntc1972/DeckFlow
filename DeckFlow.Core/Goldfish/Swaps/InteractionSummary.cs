using DeckFlow.Core.CutLab;

namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Interaction coverage for one prepared deck variant.</summary>
/// <param name="Cards">Interaction profiles, one per copy including commanders.</param>
/// <param name="Counts">Copies performing each interaction job.</param>
/// <param name="Answers">Copies answering each target category.</param>
/// <param name="SeenBy10">Probability of seeing an answer in ten library draws.</param>
/// <param name="SeenBy13">Probability of seeing an answer in thirteen library draws.</param>
/// <param name="Floors">Cut Lab minimums for the interaction roles.</param>
/// <param name="Unclear">Cards with a removal role and no identifiable removal effect.</param>
public sealed record InteractionSummary(IReadOnlyList<InteractionCard> Cards,
    IReadOnlyDictionary<InteractionJob, int> Counts, IReadOnlyDictionary<InteractionTarget, int> Answers,
    double SeenBy10, double SeenBy13, IReadOnlyDictionary<string, int> Floors, IReadOnlyList<string> Unclear)
{
    /// <summary>Counts copies that qualify for the specified Cut Lab floor.</summary>
    public int CountTowardFloor(string role)
    {
        InteractionJob jobs = role switch
        {
            CutLabRoleKeys.InteractionTargeted => InteractionJob.StopSpell | InteractionJob.RemoveOne,
            CutLabRoleKeys.InteractionMass => InteractionJob.ClearBoard,
            CutLabRoleKeys.Protection => InteractionJob.ProtectOwn,
            _ => InteractionJob.None
        };

        return Cards.Count(card => (card.Jobs & jobs) != 0);
    }
}
