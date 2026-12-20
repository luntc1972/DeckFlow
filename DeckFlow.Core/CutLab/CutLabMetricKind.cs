namespace DeckFlow.Core.CutLab;

/// <summary>Granular metric identity for one rendered Cut Lab line item.</summary>
public enum CutLabMetricKind
{
    /// <summary>Commander-on-time probability.</summary>
    CommanderOnTime,

    /// <summary>Keepable-hand percentage.</summary>
    KeepableHand,

    /// <summary>Composite mana and color reliability read.</summary>
    ManaColorReliability,

    /// <summary>Early interaction availability.</summary>
    EarlyInteraction,

    /// <summary>Plan-presence percentage.</summary>
    PlanPresence,

    /// <summary>Commander-by-turn fixed default for Phase 103.</summary>
    CommanderByTurn,

    /// <summary>Engine-by-turn fixed default for Phase 103.</summary>
    EngineByTurn,

    /// <summary>Representative-line-by-turn fixed default for Phase 103.</summary>
    RepresentativeLineByTurn,

    /// <summary>Flood risk line.</summary>
    Flood,

    /// <summary>Screw risk line.</summary>
    Screw,

    /// <summary>Curve risk line.</summary>
    Curve,
}
