namespace DeckFlow.Core.Goldfish;

/// <summary>An Oracle line after reminder text removal and its reading status.</summary>
/// <param name="Text">The line text.</param>
/// <param name="Status">The reading status.</param>
public sealed record GoldfishOracleLine(string Text, GoldfishLineStatus Status)
{
    internal bool OnlyTierRead { get; init; }
    internal int MinimumCharge { get; init; }

    /// <summary>The reason supplied for an approximate reading.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ApproximationReason { get; init; }

    internal bool NeedsReading => Status is GoldfishLineStatus.PartlyRead or GoldfishLineStatus.Unread;
}
