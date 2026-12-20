namespace DeckFlow.Core.CutLab;

/// <summary>Resolved floor payload for one Cut Lab role, including default provenance and user override state.</summary>
public sealed record CutLabResolvedFloor
{
    /// <summary>Stable serialized role key for this floor row.</summary>
    public string Role { get; init; } = string.Empty;

    /// <summary>Effective floor after merging the derived default with any user override.</summary>
    public int Floor { get; init; }

    /// <summary>True when the effective floor came from a user-set persisted override.</summary>
    public bool IsUserSet { get; init; }

    /// <summary>Freshly derived effective default before any user override merge; resets restore this max(bracket, commander) value.</summary>
    public int DefaultValue { get; init; }

    /// <summary>Bracket band before commander-aware max() resolution and before the plan delta is applied.</summary>
    public int BracketValue { get; init; }

    /// <summary>Freshly derived commander-specific floor when one matched; otherwise null.</summary>
    public int? CommanderValue { get; init; }

    /// <summary>Tier used to resolve the default values.</summary>
    public int ResolvedBracket { get; init; }

    /// <summary>Old-scale row used as an approximation for this floor, if any.</summary>
    public int? ApproximateOldRow { get; init; }

    /// <summary>True for tier 1 or a tier inferred from play experience.</summary>
    public bool BracketWasFallback { get; init; }

    /// <summary>Strategy-plan raise applied after bracket and commander default resolution.</summary>
    public int PlanDelta { get; init; }
}
