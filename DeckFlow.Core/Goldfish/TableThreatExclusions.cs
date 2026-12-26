namespace DeckFlow.Core.Goldfish;

/// <summary>Excluded card counts by reason.</summary>
/// <param name="Unread">Card names with no effects the simulator can compare.</param>
/// <param name="Repeated">Card names with more than one copy.</param>
/// <param name="Commander">Commander names excluded from consideration.</param>
public sealed record TableThreatExclusions(
    int Unread,
    int Repeated,
    int Commander);
