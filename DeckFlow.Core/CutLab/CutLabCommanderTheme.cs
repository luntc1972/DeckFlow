namespace DeckFlow.Core.CutLab;

/// <summary>Serializable checked EDHREC commander theme.</summary>
public sealed record CutLabCommanderTheme
{
    /// <summary>EDHREC theme slug (URL key).</summary>
    public string Slug { get; init; } = string.Empty;

    /// <summary>Display name for the theme.</summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>Deck count for this theme in the EDHREC corpus.</summary>
    public int DeckCount { get; init; }
}
