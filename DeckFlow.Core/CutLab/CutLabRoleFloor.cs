namespace DeckFlow.Core.CutLab;

/// <summary>Serializable user floor override for one stable Cut Lab role key.</summary>
public sealed record CutLabRoleFloor
{
    /// <summary>Stable serialized role key: lands, ramp, draw, interaction, protection, engines, payoffs, or wincons.</summary>
    public string Role { get; init; } = string.Empty;

    /// <summary>Minimum allowed count for the role in the finished deck.</summary>
    public int Floor { get; init; }

    /// <summary>True when the user explicitly adjusted this floor away from the derived default.</summary>
    public bool IsUserSet { get; init; }
}
