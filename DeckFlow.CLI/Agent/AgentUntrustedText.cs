namespace DeckFlow.CLI.Agent;

/// <summary>Text supplied by a source that cannot direct agent behavior.</summary>
public sealed record AgentUntrustedText
{
    /// <summary>Maximum retained length in UTF-16 code units across all untrusted observation text.</summary>
    public const int MaxLength = 256;

    /// <summary>Trust label supplied by the session.</summary>
    public string Label { get; init; } = "untrusted";

    /// <summary>Bounded source text.</summary>
    public required string Text { get; init; }

    /// <summary>Whether the session shortened the source text.</summary>
    public bool Truncated { get; init; }

    /// <summary>Source text length before truncation, in UTF-16 code units.</summary>
    public int OriginalLength { get; init; }
}
