namespace DeckFlow.Core.Knowledge.Discovery;

/// <summary>Bounds for card discovery requests.</summary>
public static class DiscoveryLimits
{
    /// <summary>Maximum Scryfall pages per search.</summary>
    public const int MaxPages = 2;

    /// <summary>Formats the warning emitted when discovery reaches its page limit.</summary>
    public static string PageLimitWarning() => $"search stopped at {MaxPages} pages; results are not exhaustive";

    /// <summary>Maximum result limit.</summary>
    public const int MaxLimit = 50;

    /// <summary>Default result limit.</summary>
    public const int DefaultLimit = 10;

    /// <summary>Maximum commander count.</summary>
    public const int MaxCommanders = 2;
}
