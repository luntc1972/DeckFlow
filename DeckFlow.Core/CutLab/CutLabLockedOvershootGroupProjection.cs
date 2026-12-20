namespace DeckFlow.Core.CutLab;

/// <summary>Groups locked cards that exceed a role target for Cut Lab overshoot guidance.</summary>
internal sealed record CutLabLockedOvershootGroupProjection(
    string RoleLabel,
    IReadOnlyList<string> CardNames);
