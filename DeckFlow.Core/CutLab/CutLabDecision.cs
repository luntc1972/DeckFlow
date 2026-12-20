namespace DeckFlow.Core.CutLab;

/// <summary>Compact persisted decision log entry for one card outcome in one round.</summary>
public sealed record CutLabDecision
{
    /// <summary>Display card name this decision applies to.</summary>
    public string CardName { get; init; } = string.Empty;

    /// <summary>The recorded decision outcome.</summary>
    public CutLabDecisionKind Kind { get; init; }

    /// <summary>Stable round key or display name where the decision was recorded.</summary>
    public string Round { get; init; } = string.Empty;

    /// <summary>Whether checked commander themes were available when this decision was recorded; null for legacy state.</summary>
    public bool? CheckedCommanderThemesAvailable { get; init; }

    /// <summary>Monotonic decision order used for restore-any and most-recent evaluation.</summary>
    public int Ordinal { get; init; }
}
