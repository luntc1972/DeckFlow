namespace DeckFlow.Studio.Services;

/// <summary>Storage areas for published and withdrawn artifacts.</summary>
public enum PublishedArea
{
    /// <summary>Artifacts available to readers.</summary>
    Published,
    /// <summary>Artifacts retained for later restoration.</summary>
    Unpublished
}
