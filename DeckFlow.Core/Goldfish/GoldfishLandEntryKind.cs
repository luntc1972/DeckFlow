namespace DeckFlow.Core.Goldfish;

/// <summary>Entry requirements read from a land face.</summary>
internal enum GoldfishLandEntryKind
{
    /// <summary>Use the profiled default tap state.</summary>
    None,

    /// <summary>Control at least the specified number of lands, optionally of a matching type.</summary>
    AtLeastLands,

    /// <summary>Control at most the specified number of lands.</summary>
    AtMostLands,

    /// <summary>Control at least the specified number of basic lands.</summary>
    AtLeastBasicLands,

    /// <summary>Reveal a land with a matching type from hand.</summary>
    RevealLand,

    /// <summary>Have at least the specified number of living opponents.</summary>
    Opponents,

    /// <summary>Have opponents who collectively control at least the specified number of lands.</summary>
    OpponentLands,

    /// <summary>Control a legendary creature.</summary>
    LegendaryCreature,

    /// <summary>Pay life to enter untapped.</summary>
    PayLife,
}
