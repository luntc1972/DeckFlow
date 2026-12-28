namespace DeckFlow.Core.Manabase;

/// <summary>Compares a physical Commander library slot with an inert card and an explicit proposal.</summary>
public sealed record CommanderGoalComparisonRequest(
    IReadOnlyList<CommanderGoalLibrarySlot> BaselineSlots,
    CommanderGoalLibrarySlot Proposal,
    SpellRequirement Commander,
    int DeadlineTurn)
{
    /// <summary>Fixed-cost instant to hold after the first cast, when requested.</summary>
    public SpellRequirement? Answer { get; init; }

    /// <summary>Number of shared trials sampled per variant.</summary>
    public int Trials { get; init; } = CastabilitySimulator.DefaultTrials;

    /// <summary>Seed for the shared physical-slot schedule.</summary>
    public int Seed { get; init; }

    /// <summary>Use the configured mana quantity for each source.</summary>
    public bool UseManaQuantity { get; init; }

    /// <summary>Require color coverage in the existing Manabase keep policy.</summary>
    public bool ColorAwareMulligan { get; init; }

    /// <summary>Check the colored costs of ramp and reserve its deploy mana.</summary>
    public bool GateRampOnCastable { get; init; }

    /// <summary>Allow the existing fixed one-shot burst model.</summary>
    public bool RitualBurst { get; init; }

    /// <summary>Check true colorless and snow pips.</summary>
    public bool ColorlessSnow { get; init; }
}
