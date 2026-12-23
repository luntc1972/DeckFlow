namespace DeckFlow.Core.Knowledge;

/// <summary>
/// Stable outcome labels for the card identity collision repair report.
/// </summary>
public static class CardIdentityCollisionOutcomeClasses
{
    /// <summary>The deck is queued for processing.</summary>
    public const string Pending = "pending";

    /// <summary>The source returned a 404 and the deck was archived.</summary>
    public const string ArchivedOn404 = "archived on 404";

    /// <summary>The deck was skipped after a failure.</summary>
    public const string Failed = "failed";

    /// <summary>The deck was emptied because it failed a legality check.</summary>
    public const string EmptiedForLegality = "emptied for legality";

    /// <summary>A post-apply harvest removed the collision.</summary>
    public const string Repaired = "repaired";

    /// <summary>A processed, unskipped deck has no matching row, but a post-apply live rewrite is unconfirmed.</summary>
    public const string ClearRewriteUnconfirmed = "clear, rewrite unconfirmed";

    /// <summary>A matching row is still stored or the queue row is missing.</summary>
    public const string NotRepaired = "not repaired";
}
