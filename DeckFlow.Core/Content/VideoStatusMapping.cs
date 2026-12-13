using DeckFlow.Core.Knowledge;

namespace DeckFlow.Core.Content;

/// <summary>Maps stored distillation statuses to video display statuses.</summary>
public static class VideoStatusMapping
{
    /// <summary>Returns the display status for a video pending distillation.</summary>
    public static VideoStatus FromPendingDistillStatus(string? distillStatus)
        => distillStatus switch
        {
            DistillationValidation.DistillStatusFailed => VideoStatus.Failed,
            DistillationValidation.DistillStatusFiltered => VideoStatus.Filtered,
            _ => VideoStatus.Harvested,
        };
}
