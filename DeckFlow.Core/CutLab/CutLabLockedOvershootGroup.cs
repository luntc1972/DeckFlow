namespace DeckFlow.Core.CutLab;

/// <summary>One grouped role bucket inside the locked-overshoot advisory.</summary>
public sealed record CutLabLockedOvershootGroup(
    string RoleKey,
    IReadOnlyList<string> CardNames);
