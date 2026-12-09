namespace DeckFlow.Web.Models.CutLab;

/// <summary>Loaded board quantities and the user's board inclusion choices at intake.</summary>
/// <param name="SideboardIncluded">Whether the sideboard was selected for inclusion.</param>
/// <param name="MaybeboardIncluded">Whether the considering or maybeboard was selected for inclusion.</param>
/// <param name="BoardsUnavailable">Whether the fallback import could not load additional boards.</param>
/// <param name="SideboardCount">Raw loaded sideboard card quantity.</param>
/// <param name="MaybeboardCount">Raw loaded considering or maybeboard card quantity.</param>
public sealed record CutLabBoardSelection(
    bool SideboardIncluded,
    bool MaybeboardIncluded,
    bool BoardsUnavailable,
    int SideboardCount,
    int MaybeboardCount);
