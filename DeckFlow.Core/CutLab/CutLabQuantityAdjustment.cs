namespace DeckFlow.Core.CutLab;

/// <summary>Compact persisted copy-delta adjustment for one card name in the working list.</summary>
public sealed record CutLabQuantityAdjustment
{
    /// <summary>Display card name this adjustment applies to.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Signed net copy delta applied on top of the decision-derived quantity.</summary>
    public int Delta { get; init; }

    /// <summary>True when this adjustment can materialize a basic land not present in the imported pool.</summary>
    public bool IsAddedBasic { get; init; }
}
