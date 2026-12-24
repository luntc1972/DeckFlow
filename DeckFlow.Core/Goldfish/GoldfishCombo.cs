namespace DeckFlow.Core.Goldfish;

/// <summary>A winning combination identified before simulation.</summary>
public sealed record GoldfishCombo
{
    /// <summary>Creates a combo from its named pieces.</summary>
    public GoldfishCombo(IReadOnlyList<string> cardNames)
    {
        CardNames = Array.AsReadOnly(cardNames.ToArray());
    }

    /// <summary>Card names that must all be available to attempt the combo.</summary>
    public IReadOnlyList<string> CardNames { get; }
}
