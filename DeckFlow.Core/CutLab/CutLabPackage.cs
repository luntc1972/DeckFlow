namespace DeckFlow.Core.CutLab;

/// <summary>Serializable named package that can lock or unlock its assigned member cards together.</summary>
public sealed record CutLabPackage
{
    /// <summary>Stable package identifier referenced by assigned pool cards.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>User-facing package name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>True when the package is currently locked as a unit.</summary>
    public bool Locked { get; init; }
}
