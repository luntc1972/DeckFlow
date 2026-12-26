namespace DeckFlow.Core.Agent.Workbench;

/// <summary>A nonfatal legality notice from the CLI draft envelope.</summary>
public sealed record AgentDraftLegalityNotice
{
    /// <summary>The stable diagnostic code.</summary>
    public required string Code { get; init; }

    /// <summary>The card names included in the envelope.</summary>
    public required IReadOnlyList<string> Cards { get; init; }

    /// <summary>The full number of affected cards.</summary>
    public required int Count { get; init; }

    /// <summary>The counted deck size when supplied.</summary>
    public long? Total { get; init; }
}
