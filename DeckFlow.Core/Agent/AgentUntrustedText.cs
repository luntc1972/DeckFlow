namespace DeckFlow.Core.Agent;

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

    /// <summary>Wraps provider prose and limits its length without splitting a surrogate pair.</summary>
    public static AgentUntrustedText FromProvider(string text)
    {
        var length = Math.Min(text.Length, AgentUntrustedText.MaxLength);
        if (length < text.Length && char.IsHighSurrogate(text[length - 1]) && char.IsLowSurrogate(text[length]))
        {
            length--;
        }

        return new AgentUntrustedText
        {
            Text = text[..length],
            Truncated = length < text.Length,
            OriginalLength = text.Length,
        };
    }
}
