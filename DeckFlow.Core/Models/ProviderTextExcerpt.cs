namespace DeckFlow.Core.Models;

/// <summary>Provider prose bounded to a fixed length, with the facts needed to report truncation.</summary>
public readonly record struct ProviderTextExcerpt
{
    /// <summary>Maximum retained length in UTF-16 code units.</summary>
    public const int MaxLength = 256;

    /// <summary>Bounded source text.</summary>
    public required string Text { get; init; }

    /// <summary>Whether the source text was shortened.</summary>
    public bool Truncated { get; init; }

    /// <summary>Source text length before truncation, in UTF-16 code units.</summary>
    public int OriginalLength { get; init; }

    /// <summary>Bounds provider prose without splitting a surrogate pair.</summary>
    public static ProviderTextExcerpt From(string text)
    {
        var length = Math.Min(text.Length, MaxLength);
        if (length < text.Length && char.IsHighSurrogate(text[length - 1]) && char.IsLowSurrogate(text[length]))
        {
            length--;
        }

        return new ProviderTextExcerpt
        {
            Text = text[..length],
            Truncated = length < text.Length,
            OriginalLength = text.Length,
        };
    }
}
