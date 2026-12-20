namespace DeckFlow.Core.CutLab;

/// <summary>The seven shared metric families every Cut Lab simulation surface consumes.</summary>
public enum CutLabMetricFamily
{
    /// <summary>Commander castability by the relevant early turn.</summary>
    CommanderOnTime,

    /// <summary>Opening-hand keepability.</summary>
    KeepableHand,

    /// <summary>Mana and color reliability.</summary>
    ManaColorReliability,

    /// <summary>Early interaction availability.</summary>
    EarlyInteraction,

    /// <summary>Opening-hand plan presence.</summary>
    PlanPresence,

    /// <summary>Fixed cEDH category-by-turn checkpoints for Phase 103.</summary>
    CategoryByTurn,

    /// <summary>Flood, screw, and curve risk lines.</summary>
    FloodScrewCurveRisk,
}
