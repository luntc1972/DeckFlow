namespace DeckFlow.Core.Agent;

/// <summary>Stable reason for a failed or unverifiable deck validation check.</summary>
public enum AgentDeckValidationReason
{
    /// <summary>The run or pool mode is not supported.</summary>
    InvalidRunSpec,

    /// <summary>A deck entry has an invalid quantity or zone.</summary>
    InvalidQuantity,

    /// <summary>A card lacks a resolved canonical identity.</summary>
    CanonicalIdentityUnknown,

    /// <summary>Multiple entries represent the same canonical card.</summary>
    DuplicateCard,

    /// <summary>The deck count is incompatible with the mode or completion requirement.</summary>
    CardCount,

    /// <summary>The sealed commander slots do not match the command zone.</summary>
    CommanderSlots,

    /// <summary>Commander rules facts are unavailable.</summary>
    CommanderEligibilityUnknown,

    /// <summary>A commander is not eligible to occupy the command zone.</summary>
    CommanderEligibility,

    /// <summary>The commanders do not have a compatible pairing ability.</summary>
    CommanderPair,

    /// <summary>Card legality facts are unavailable.</summary>
    LegalityUnknown,

    /// <summary>The combined commander color identity cannot be established.</summary>
    ColorIdentityUnknown,

    /// <summary>A card falls outside the commander's color identity.</summary>
    ColorIdentity,

    /// <summary>A card is banned or not legal in Commander.</summary>
    BannedCard,

    /// <summary>A card exceeds its legal copy limit.</summary>
    CopyLimit,

    /// <summary>A card or quantity lies outside the sealed pool.</summary>
    Pool,

    /// <summary>A locked card quantity or zone changed.</summary>
    LockedQuantity,

    /// <summary>A prohibited card occurs in the deck.</summary>
    ProhibitedCard,

    /// <summary>A required package's exact card quantities are not met.</summary>
    RequiredPackage,

    /// <summary>Required package conditions need independent evidence.</summary>
    RequiredPackageConditions,

    /// <summary>A user-confirmed required card was removed without approval.</summary>
    RequiredIntent,

    /// <summary>The Game Changer quantity exceeds the sealed cap.</summary>
    GameChangerCap,

    /// <summary>The sealed Game Changer cap cannot be verified.</summary>
    GameChangerCapUnknown,

    /// <summary>Locked and required cards alone exceed the Game Changer cap.</summary>
    RequiredGameChangersExceedCap,

    /// <summary>The change did not conform to the restrictions violated by its immediate parent.</summary>
    Conform
}
