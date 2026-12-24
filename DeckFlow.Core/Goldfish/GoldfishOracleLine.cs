namespace DeckFlow.Core.Goldfish;

/// <summary>An Oracle line after reminder text removal and its reading status.</summary>
/// <param name="Text">The line text.</param>
/// <param name="Status">The reading status.</param>
public sealed record GoldfishOracleLine(string Text, GoldfishLineStatus Status)
{
    internal int MinimumCharge { get; init; }

    internal bool NeedsReading => Status is GoldfishLineStatus.PartlyRead or GoldfishLineStatus.Unread;
}
