namespace DeckFlow.Core.CutLab;

/// <summary>Persisted added and removed role keys for one pool card.</summary>
public sealed record CutLabRoleOverride
{
    /// <summary>Display name of the overridden card.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Role keys added to classifier output.</summary>
    public IReadOnlyList<string> Added { get; init; } = [];

    /// <summary>Role keys removed from classifier output.</summary>
    public IReadOnlyList<string> Removed { get; init; } = [];
}
