namespace DeckFlow.Core.Goldfish;

/// <summary>A profiled Commander deck ready for simulation.</summary>
public sealed record GoldfishDeck
{
    /// <summary>Immutable rules used when profiling this deck.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public GoldfishCardRules CardRules
    {
        get => Facts.CardRules;
        // Initializers and record copies must change the catalog and its derived facts together.
        init => Facts = new GoldfishDeckFacts(this, value);
    }

    /// <summary>Creates a deck with one or two commanders and 60 to 99 library cards.</summary>
    /// <exception cref="InvalidOperationException">The commander or library count is outside the supported range.</exception>
    public GoldfishDeck(
        IReadOnlyList<GoldfishCard> commanders,
        IReadOnlyList<GoldfishCard> library,
        IReadOnlyList<GoldfishCombo> combos,
        GoldfishCardRules? cardRules = null)
    {
        if (commanders.Count is < 1 or > 2)
        {
            throw new InvalidOperationException("A goldfish deck needs one or two commanders.");
        }

        if (library.Count is < 60 or > 99)
        {
            throw new InvalidOperationException("A goldfish deck needs 60 to 99 library cards.");
        }

        Commanders = Array.AsReadOnly(commanders.ToArray());
        Library = Array.AsReadOnly(library.ToArray());
        Combos = Array.AsReadOnly(combos.ToArray());
        Coverage = new GoldfishCoverage(Commanders, Library);
        UnmodelledCardNames = Array.AsReadOnly(Commanders.Concat(Library)
            .Where(card => !card.IsModelled)
            .Select(card => card.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray());
        Facts = new GoldfishDeckFacts(this, cardRules ?? GoldfishCardRules.Default);
    }

    internal GoldfishDeckFacts Facts { get; private init; }

    internal bool BreakTiesBySlot { get; init; }

    /// <summary>Cards that start in the command zone.</summary>
    public IReadOnlyList<GoldfishCard> Commanders { get; }

    /// <summary>Cards in the library, with one entry per physical copy.</summary>
    public IReadOnlyList<GoldfishCard> Library { get; }

    /// <summary>Winning combos supplied by the caller.</summary>
    public IReadOnlyList<GoldfishCombo> Combos { get; }

    /// <summary>Distinct names of cards with no supported gameplay profile.</summary>
    public IReadOnlyList<string> UnmodelledCardNames { get; }

    /// <summary>Oracle reading coverage for this deck.</summary>
    public GoldfishCoverage Coverage { get; }
}
