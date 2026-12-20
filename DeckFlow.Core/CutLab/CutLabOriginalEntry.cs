namespace DeckFlow.Core.CutLab;

/// <summary>Serializable light snapshot of one original imported deck entry.</summary>
public sealed record CutLabOriginalEntry
{
    /// <summary>Display card name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Quantity of this card in the original imported list.</summary>
    public int Quantity { get; init; }

    /// <summary>Original builder board placement for this entry.</summary>
    public string Board { get; init; } = string.Empty;

    /// <summary>Optional original printing set code.</summary>
    public string? SetCode { get; init; }

    /// <summary>Optional original printing collector number.</summary>
    public string? CollectorNumber { get; init; }

    /// <summary>Optional original builder category tag or label.</summary>
    public string? Category { get; init; }
}
