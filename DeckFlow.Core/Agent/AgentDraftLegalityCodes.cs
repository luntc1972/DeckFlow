namespace DeckFlow.Core.Agent;

/// <summary>Identifies the legality warnings emitted for an agent draft.</summary>
public static class AgentDraftLegalityCodes
{
    /// <summary>A commander is ineligible.</summary>
    public const string CommanderNotEligible = "commander-not-eligible";

    /// <summary>The commanders cannot be paired.</summary>
    public const string CommanderPairNotLegal = "commander-pair-not-legal";

    /// <summary>A card is banned in Commander.</summary>
    public const string BannedInCommander = "banned-in-commander";

    /// <summary>A card is not legal in Commander.</summary>
    public const string NotLegalInCommander = "not-legal-in-commander";

    /// <summary>A card is outside the commanders’ color identity.</summary>
    public const string OutsideColourIdentity = "outside-colour-identity";

    /// <summary>The draft contains duplicate cards.</summary>
    public const string DuplicateCards = "duplicate-cards";

    /// <summary>The draft has the wrong deck size.</summary>
    public const string DeckSize = "deck-size";

    /// <summary>Card legality could not be checked.</summary>
    public const string LegalityUnchecked = "legality-unchecked";
}
