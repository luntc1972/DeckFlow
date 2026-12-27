using DeckFlow.Core.Goldfish;

namespace DeckFlow.CLI.AgentTools.Dto;

internal sealed class SwapTestCardReadingData(GoldfishCard card)
{
    public string Name { get; } = card.Name;
    public GoldfishCardStatus ReadingStatus { get; } = card.ReadingStatus;
    public bool Approximate { get; } = card.Lines.Any(line => line.Status == GoldfishLineStatus.Approximate);
    public IReadOnlyList<GoldfishOracleLine> UnreadLines { get; } = card.Lines
        .Where(line => line.Status is GoldfishLineStatus.Unread or GoldfishLineStatus.PartlyRead).ToArray();
}
