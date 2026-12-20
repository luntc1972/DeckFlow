namespace DeckFlow.Core.CutLab;

/// <summary>Serializable pool card entry tracked in the Cut Lab working session.</summary>
public sealed record CutLabPoolCard
{
    /// <summary>Display card name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Quantity of this card in the imported pool.</summary>
    public int Quantity { get; init; }

    /// <summary>Resolved type line used for bulk role-group lock rules.</summary>
    public string TypeLine { get; init; } = string.Empty;

    /// <summary>True when this card is the resolved commander for the imported pool.</summary>
    public bool IsCommander { get; init; }

    /// <summary>True when this card is protected from future cuts.</summary>
    public bool IsLocked { get; init; }

    /// <summary>Optional package identifier grouping this card with other protected cards.</summary>
    public string? PackageId { get; init; }

    /// <summary>Last known popup CMC captured from the current working-pool simulation, when available.</summary>
    public int? LastKnownCmc { get; init; }

    /// <summary>Last known popup castability percentage captured from the current working-pool simulation, when available.</summary>
    public double? LastKnownCastPercent { get; init; }
}
