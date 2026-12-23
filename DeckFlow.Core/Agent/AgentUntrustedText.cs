using DeckFlow.Core.Models;

namespace DeckFlow.Core.Agent;

/// <summary>Text supplied by a source that cannot direct agent behavior.</summary>
public sealed record AgentUntrustedText
{
    /// <summary>Maximum retained length in UTF-16 code units for provider excerpts created by FromProvider.</summary>
    public const int MaxLength = ProviderTextExcerpt.MaxLength;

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
        return FromExcerpt(ProviderTextExcerpt.From(text));
    }

    /// <summary>Wraps an already-bounded provider excerpt without retaining any further text.</summary>
    public static AgentUntrustedText FromExcerpt(ProviderTextExcerpt excerpt)
    {
        return new AgentUntrustedText
        {
            Text = excerpt.Text,
            Truncated = excerpt.Truncated,
            OriginalLength = excerpt.OriginalLength,
        };
    }
}
