using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>One exact Oracle line, the required source types, and its supported effect.</summary>
internal sealed record GoldfishPrintedAbility(string Line, CardType RequiredTypes, Effect Effect, Effect? AdditionalEffect = null)
{
    // The printed rule owns this form even when disabled or superseding a generic partial reading.
    internal bool ShareResource { get; init; }
    internal string? WordingPrefix { get; init; }
    internal string[]? FollowingLines { get; init; }
    internal string? AlternateLine { get; init; }
    internal bool AllowQuotedReminder { get; init; }
}
