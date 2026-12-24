namespace DeckFlow.Core.Goldfish;

/// <summary>A validated interpretation of one Oracle line.</summary>
public sealed record GoldfishReading
{
    internal GoldfishReading(string card, string line, GoldfishReadingOutcome outcome, IReadOnlyList<GoldfishCard.Effect> effects)
    {
        Card = card;
        Line = line;
        Outcome = outcome;
        Effects = effects;
    }

    /// <summary>The card name as supplied by the reader.</summary>
    public string Card { get; }

    /// <summary>The Oracle line as supplied by the reader.</summary>
    public string Line { get; }

    /// <summary>How the line can be represented.</summary>
    public GoldfishReadingOutcome Outcome { get; }

    /// <summary>The existing game effects that replace the line.</summary>
    public IReadOnlyList<GoldfishCard.Effect> Effects { get; }
}
