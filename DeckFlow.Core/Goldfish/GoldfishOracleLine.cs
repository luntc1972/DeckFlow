namespace DeckFlow.Core.Goldfish;

/// <summary>An Oracle line after reminder text removal and its reading status.</summary>
/// <param name="Text">The line text.</param>
/// <param name="Status">The reading status.</param>
public sealed record GoldfishOracleLine(string Text, GoldfishLineStatus Status)
{
    internal int MinimumCharge { get; init; }

    /// <summary>The reason supplied for an approximate reading.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ApproximationReason { get; init; }

    /// <summary>Whether the current reading came from an embedded card rule.</summary>
    internal bool FromCardRule { get; init; }

    /// <summary>Whether this Oracle line belongs to an alternate face.</summary>
    internal bool BackFace { get; init; }

    internal bool NeedsReading => Status is GoldfishLineStatus.PartlyRead or GoldfishLineStatus.Unread;
}
