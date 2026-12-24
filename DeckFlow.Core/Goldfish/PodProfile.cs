namespace DeckFlow.Core.Goldfish;

/// <summary>Speed, interaction and pressure parameters for one rival at a Commander bracket.</summary>
public sealed class PodProfile
{
    private PodProfile(
        int bracket,
        (int Minimum, int Mode, int Maximum) winTurns,
        (int Minimum, int Maximum) removal,
        (int Minimum, int Maximum) sweepers,
        (int Minimum, int Maximum) counters,
        double extraDrawChance,
        double manaOpenChance,
        double pressureGrowth,
        int retryDelay)
    {
        Bracket = bracket;
        WinTurns = winTurns;
        Removal = removal;
        Sweepers = sweepers;
        Counters = counters;
        ExtraDrawChance = extraDrawChance;
        ManaOpenChance = manaOpenChance;
        PressureGrowth = pressureGrowth;
        RetryDelay = retryDelay;
    }

    /// <summary>Commander bracket represented by this profile.</summary>
    public int Bracket { get; }

    /// <summary>Win-attempt turn distribution. Shape is an assumption anchored to Wizards' December 14, 2026 bracket guidance for brackets 3 and 4. Bracket 5 assumes a cEDH-leaning table.</summary>
    public (int Minimum, int Mode, int Maximum) WinTurns { get; }

    /// <summary>Spot removal count range from the middle half of ScrollVault's 6,532 decks before December 14, 2026.</summary>
    public (int Minimum, int Maximum) Removal { get; }

    /// <summary>Sweeper count range from ScrollVault. The bracket 4 spread is an assumption.</summary>
    public (int Minimum, int Maximum) Sweepers { get; }

    /// <summary>Counterspell count range from ScrollVault.</summary>
    public (int Minimum, int Maximum) Counters { get; }

    /// <summary>Chance of drawing an extra card each turn (assumption).</summary>
    public double ExtraDrawChance { get; }

    /// <summary>Chance a rival has mana open to use an answer (assumption).</summary>
    public double ManaOpenChance { get; }

    /// <summary>Increase in maximum chip damage per turn after pressure starts (assumption).</summary>
    public double PressureGrowth { get; }

    /// <summary>Turns until another win attempt after one is stopped (assumption).</summary>
    public int RetryDelay { get; }

    /// <summary>Returns the profile for bracket 3, 4 or 5.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The bracket lies outside 3 through 5.</exception>
    public static PodProfile ForBracket(int bracket) => bracket switch
    {
        3 => new(3, (5, 9, 13), (3, 7), (1, 4), (0, 3), .25, .60, .9, 3),
        4 => new(4, (4, 7, 10), (3, 7), (1, 3), (0, 5), .35, .70, .8, 2),
        5 => new(5, (2, 5, 9), (2, 6), (0, 2), (2, 11), .50, .85, .4, 2),
        _ => throw new ArgumentOutOfRangeException(nameof(bracket), "Bracket must be 3, 4 or 5."),
    };
}
