namespace DeckFlow.Core.Agent;

/// <summary>
/// Supported goal vocabulary; bracket is a tool input, not a verified criterion.
/// </summary>
public enum AgentGoalKind
{
    /// <summary>Unadjusted castability.</summary>
    Castability = 0,

    /// <summary>Count of cards in a role.</summary>
    RoleCount = 1,

    /// <summary>Deck card count.</summary>
    DeckCount = 2,

    /// <summary>Preservation of an evidenced package.</summary>
    RequiredPackage = 3,

    /// <summary>Qualitative strategic assessment.</summary>
    StrategicAssessment = 4,

    /// <summary>Unverified bracket criterion; not supported as a goal.</summary>
    Bracket = 5
}
