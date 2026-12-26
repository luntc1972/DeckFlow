namespace DeckFlow.Core.Goldfish;

/// <summary>How much of an Oracle line the simulator reads.</summary>
public enum GoldfishLineStatus
{
    /// <summary>Every instruction on the line is covered.</summary>
    Read,
    /// <summary>At least one instruction is covered and at least one is uncovered.</summary>
    PartlyRead,
    /// <summary>No instruction on the line is covered.</summary>
    Unread,
    /// <summary>Read by a validated AI interpretation.</summary>
    AiRead,

    /// <summary>Read using approximate effects.</summary>
    Approximate,
}
