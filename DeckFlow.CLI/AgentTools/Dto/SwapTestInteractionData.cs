using DeckFlow.Core.CutLab;
using DeckFlow.Core.Goldfish.Swaps;

namespace DeckFlow.CLI.AgentTools.Dto;

internal sealed class SwapTestInteractionData(InteractionSummary summary)
{
    public IReadOnlyDictionary<InteractionJob, int> Counts { get; } = summary.Counts;
    public IReadOnlyDictionary<string, SwapTestFloorData> Floors { get; } = summary.Floors.ToDictionary(
        floor => floor.Key switch
        {
            CutLabRoleKeys.InteractionTargeted => "StopSpellOrRemoveOne",
            CutLabRoleKeys.InteractionMass => nameof(InteractionJob.ClearBoard),
            CutLabRoleKeys.Protection => nameof(InteractionJob.ProtectOwn),
            _ => floor.Key,
        },
        floor => new SwapTestFloorData(summary.CountTowardFloor(floor.Key), floor.Value));
    public IReadOnlyList<SwapTestInteractionCardData> Cards { get; } = DescribeCards(summary.Cards);
    public IReadOnlyList<string> UnclearCards { get; } = summary.Unclear;

    internal static SwapTestInteractionCardData[] DescribeCards(IEnumerable<InteractionCard> cards) =>
        cards.GroupBy(card => card).Select(group => new SwapTestInteractionCardData(group.Key, group.Count())).ToArray();

    internal static InteractionCard[] AddedCards(InteractionSummary before, InteractionSummary after)
    {
        var previous = before.Cards.ToLookup(card => card);
        return after.Cards.GroupBy(card => card).SelectMany(group => group.Skip(previous[group.Key].Count())).ToArray();
    }

    internal int? Floor(string role) => summary.Floors.TryGetValue(role, out int value) ? value : null;

    internal int CountTowardFloor(string role) => summary.CountTowardFloor(role);
}
