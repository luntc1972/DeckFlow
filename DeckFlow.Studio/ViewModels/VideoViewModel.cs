using DeckFlow.Core.Content;

namespace DeckFlow.Studio.ViewModels;

/// <summary>
/// Mutable per-video view model for the Harvest + Distill page: identity + display fields plus the
/// UI-mutable <see cref="Selected"/>, <see cref="Status"/>, and <see cref="PendingBlock"/> flags.
/// Extracted from the Harvest page code-behind (H1 split) so the pure selection/planning logic in
/// <see cref="HarvestPlanner"/> can operate on it and be unit-tested without a bUnit render.
/// </summary>
public sealed class VideoViewModel
{
    /// <summary>YouTube video identifier.</summary>
    public string VideoId { get; }

    /// <summary>Canonical watch URL.</summary>
    public string Url { get; }

    /// <summary>Video title.</summary>
    public string Title { get; }

    /// <summary>Publish timestamp, when known.</summary>
    public DateTimeOffset? PublishedUtc { get; }

    /// <summary>Resolved harvest/distill status badge; mutated as the row is harvested.</summary>
    public VideoStatus Status { get; set; }

    /// <summary>The stored reason for the current status, when available.</summary>
    public string? StatusReason { get; set; }

    /// <summary>Whether the operator has selected this row for the next action.</summary>
    public bool Selected { get; set; }

    /// <summary>Whether a block confirmation is pending for this row.</summary>
    public bool PendingBlock { get; set; }

    /// <summary>
    /// The curated creator's channel ref (P87) this row was browsed under, or <see langword="null"/>
    /// for a paste-URL browse. Stamped at browse time only when the browse target still matches the
    /// selected creator, so it survives a later input edit and cannot mislink at harvest.
    /// </summary>
    public string? CreatorRef { get; set; }

    /// <summary>
    /// Paste-URL channel browse input that produced this row, or <see langword="null"/> when the
    /// row did not come from a non-playlist browse.
    /// </summary>
    public string? BrowseSource { get; set; }

    /// <summary>YouTube channel id for this video's author, when available from the listing source.</summary>
    public string? ChannelId { get; }

    /// <summary>Display name of the YouTube channel that published this video, when available.</summary>
    public string? ChannelTitle { get; }

    /// <summary>Creates a video view model from listing/status data.</summary>
    public VideoViewModel(
        string videoId,
        string url,
        string title,
        DateTimeOffset? publishedUtc,
        VideoStatus status,
        string? channelId = null,
        string? channelTitle = null)
    {
        VideoId = videoId;
        Url = url;
        Title = title;
        PublishedUtc = publishedUtc;
        Status = status;
        ChannelId = channelId;
        ChannelTitle = channelTitle;
    }
}
