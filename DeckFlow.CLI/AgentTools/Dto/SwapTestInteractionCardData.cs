using DeckFlow.Core.Goldfish.Swaps;

namespace DeckFlow.CLI.AgentTools.Dto;

internal sealed class SwapTestInteractionCardData(InteractionCard card, int copies)
{
    public string Name { get; } = card.Name;
    public int Copies { get; } = copies;
    public InteractionJob[] Jobs { get; } = Enum.GetValues<InteractionJob>()
        .Where(job => job != InteractionJob.None && (card.Jobs & job) != 0).ToArray();
    public InteractionTarget[] Hits { get; } = Enum.GetValues<InteractionTarget>()
        .Where(hit => hit != InteractionTarget.None && (card.Hits & hit) != 0).ToArray();
    public bool FromOwner { get; } = card.FromOwner;
}
