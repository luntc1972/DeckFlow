namespace DeckFlow.Core.Agent;

/// <summary>A descriptive goldfish result for a single deck version and sealed package.</summary>
public sealed record AgentGoldfishResult(
    string VersionLabel,
    string PackageId,
    int TrialCount,
    int MaximumTurn,
    int SeedBlock,
    string SimulatorVersion,
    string PlayDraw,
    IReadOnlyList<AgentGoldfishCardCopy> Unmodeled,
    IReadOnlyList<AgentGoldfishCardCopy> PartiallyModeled,
    IReadOnlyList<AgentGoldfishTurnProportion> CastableByTurn,
    AgentGoldfishProportion AssembledAndCastable,
    AgentGoldfishProportion AssembledNeverCastable,
    AgentGoldfishProportion NotAssembled,
    AgentGoldfishProportion MulliganRate,
    AgentGoldfishProportion LandScrewRate,
    AgentGoldfishProportion LandFloodRate,
    IReadOnlyList<AgentGoldfishTurnMana> MeanManaByTurn,
    string InputFingerprint);

/// <summary>An observed share of trials and its descriptive interval.</summary>
public sealed record AgentGoldfishProportion(double Proportion, AgentGoldfishInterval Interval);

/// <summary>The cumulative observed share of castable trials by a turn.</summary>
public sealed record AgentGoldfishTurnProportion(int Turn, double Proportion, AgentGoldfishInterval Interval);

/// <summary>Mean producible mana at the start of a turn's casting loop.</summary>
public sealed record AgentGoldfishTurnMana(int Turn, double Mean, AgentGoldfishInterval Interval);
