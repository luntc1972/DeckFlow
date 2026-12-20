namespace DeckFlow.Core.CutLab;

/// <summary>Per-card popup data projected from the shared manabase castability report.</summary>
public sealed record CutLabSimulationCardView
{
    /// <summary>Rounded mana value shown as CMC in the card popup.</summary>
    public int? Cmc { get; init; }

    /// <summary>Castability percentage for the current working pool.</summary>
    public double? CastPercent { get; init; }
}
