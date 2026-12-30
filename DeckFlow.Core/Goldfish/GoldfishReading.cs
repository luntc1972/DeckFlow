namespace DeckFlow.Core.Goldfish;

/// <summary>A validated interpretation of one Oracle line.</summary>
public sealed record GoldfishReading
{
    /// <summary>Carries one validated interpretation of a card's Oracle line.</summary>
    internal GoldfishReading(string card, string line, GoldfishReadingOutcome outcome, IReadOnlyList<GoldfishCard.Effect> effects,
        int entryIndex = 0, string? reason = null)
    {
        Card = card;
        Line = line;
        Outcome = outcome;
        Effects = effects;
        EntryIndex = entryIndex;
        Reason = reason;
    }

    /// <summary>The card name as supplied by the reader.</summary>
    public string Card { get; }

    /// <summary>The Oracle line as supplied by the reader.</summary>
    public string Line { get; }

    /// <summary>How the line can be represented.</summary>
    public GoldfishReadingOutcome Outcome { get; }

    /// <summary>The zero-based index in the source JSON array.</summary>
    public int EntryIndex { get; }

    /// <summary>The reason supplied for an approximate reading.</summary>
    public string? Reason { get; }

    /// <summary>Whether this reading can replace an approximate reading.</summary>
    public bool IsExact => Outcome is GoldfishReadingOutcome.Effects or GoldfishReadingOutcome.NoEffectThatMatters;

    /// <summary>The existing game effects that replace the line.</summary>
    public IReadOnlyList<GoldfishCard.Effect> Effects { get; }
}
