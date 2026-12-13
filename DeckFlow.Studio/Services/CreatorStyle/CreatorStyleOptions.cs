namespace DeckFlow.Studio.Services.CreatorStyle;

/// <summary>Controls how Studio measures creator deck categories.</summary>
public sealed class CreatorStyleOptions
{
    /// <summary>Uses deck labels and board-specific harvested roles for category measurements.</summary>
    public bool UseDeckCategoryLabels { get; init; }
}
