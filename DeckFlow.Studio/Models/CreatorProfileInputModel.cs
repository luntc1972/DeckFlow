namespace DeckFlow.Studio.Models;

/// <summary>
/// Input model for the <c>/creator-profile</c> crawl-and-measure form.
/// </summary>
public class CreatorProfileInputModel
{
    /// <summary>Creator slug persisted to the source store.</summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>Platform username used for crawl routing.</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional builder display name.</summary>
    public string? DisplayName { get; set; }

    /// <summary>Platform identifier; currently <c>archidekt</c> or <c>moxfield</c>.</summary>
    public string Platform { get; set; } = "archidekt";

    /// <summary>When true, bypasses the creator crawl freshness window and forces a re-crawl.</summary>
    public bool ForceRefresh { get; set; }
}
