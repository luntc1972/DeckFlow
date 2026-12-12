namespace DeckFlow.Core.Agent;

/// <summary>Known effects of a proposed removal on observed combo paths.</summary>
public sealed record AgentComboRemovalImpact
{
    /// <summary>Observed paths that lose a present piece when the quantity is reduced.</summary>
    public IReadOnlyList<AgentComboPath> AffectedPaths { get; init; } = [];

    /// <summary>Listed alternative paths that still have their pieces in the proposed deck.</summary>
    public IReadOnlyList<AgentComboPath> VerifiedAlternatives { get; init; } = [];

    /// <summary>Whether the card is a known dependency of several packages.</summary>
    public bool SharedBottleneck { get; init; }

    /// <summary>Whether the evidence supports negative claims about additional paths.</summary>
    public bool AbsenceKnown { get; init; }
}
