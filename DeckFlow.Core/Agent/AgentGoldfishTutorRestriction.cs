namespace DeckFlow.Core.Agent;

/// <summary>The card restriction on a modeled library search.</summary>
public enum AgentGoldfishTutorRestriction
{
    /// <summary>Any card.</summary>
    AnyCard,

    /// <summary>A basic land card.</summary>
    BasicLand,

    /// <summary>A land card.</summary>
    Land,

    /// <summary>A creature card.</summary>
    Creature,

    /// <summary>An artifact card.</summary>
    Artifact,

    /// <summary>An enchantment card.</summary>
    Enchantment,

    /// <summary>An instant card.</summary>
    Instant,

    /// <summary>A sorcery card.</summary>
    Sorcery,

    /// <summary>An instant or sorcery card.</summary>
    InstantOrSorcery
}
