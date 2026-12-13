namespace DeckFlow.Core.Agent;

/// <summary>Evidence for one evaluation of the sealed Game Changer cap.</summary>
public sealed record AgentGameChangerCapResult
{
    /// <summary>The sealed maximum quantity of Game Changers.</summary>
    public required int Cap { get; init; }

    /// <summary>The verification status of the cap for this revision.</summary>
    public required AgentGameChangerCapStatus Status { get; init; }

    /// <summary>The total number of Game Changer copies in the deck when known.</summary>
    public long? GameChangerQuantity { get; init; }

    /// <summary>
    /// The known Game Changer quantity required by locks and packages, merged by canonical ID and zone.
    /// When an identity is unresolved, the count is a lower bound.
    /// </summary>
    public long? RequiredGameChangerQuantity { get; init; }

    /// <summary>
    /// All counted Game Changers, ordered by canonical ID when over cap.
    /// These support the conform rule. The excess above the cap determines how many copies must leave.
    /// </summary>
    public IReadOnlyList<AgentGameChangerOffender> Offenders { get; init; } = [];

    /// <summary>Explanation for a failed or unknown cap.</summary>
    public string? Diagnostic { get; init; }
}
