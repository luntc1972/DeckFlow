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
    string InputFingerprint)
{
    /// <summary>The effects supplied to the simulation, keyed by card ID and copy index.</summary>
    public IReadOnlyList<AgentGoldfishCardEffects> CardEffects { get; init; } = [];
}
