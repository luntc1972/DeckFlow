namespace DeckFlow.Core.Goldfish;

/// <summary>Speed, interaction and pressure parameters for one rival at a Commander bracket.</summary>
public sealed class PodProfile
{
    /// <summary>Describes the opposition and pace used to sample a multiplayer game.</summary>
    private PodProfile(
        int bracket,
        (int Minimum, int Mode, int Maximum) winTurns,
        (int Minimum, int Maximum) removal,
        (int Minimum, int Maximum) sweepers,
        (int Minimum, int Maximum) counters,
        double extraDrawChance,
        double manaOpenChance,
        double pressureGrowth,
        int retryDelay,
        PodArchetype? archetype = null, int pressureGrace = 3, bool sweepDelaysWin = false)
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
        Archetype = archetype;
        PressureGrace = pressureGrace;
        SweepDelaysWin = sweepDelaysWin;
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

    /// <summary>Opponent archetype, or null for the bracket baseline.</summary>
    public PodArchetype? Archetype { get; }

    /// <summary>Turns of pressure buildup before damage starts.</summary>
    public int PressureGrace { get; }

    /// <summary>Whether a sweep delays this opponent's win attempt.</summary>
    public bool SweepDelaysWin { get; }

    /// <summary>Returns the profile for bracket 3, 4 or 5.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The bracket lies outside 3 through 5.</exception>
    public static PodProfile ForBracket(int bracket) => bracket switch
    {
        3 => new(3, (5, 9, 13), (3, 7), (1, 4), (0, 3), .25, .60, .9, 3, sweepDelaysWin: true),
        4 => new(4, (4, 7, 10), (3, 7), (1, 3), (0, 5), .35, .70, .8, 2, sweepDelaysWin: true),
        5 => new(5, (2, 5, 9), (2, 6), (0, 2), (2, 11), .50, .85, .4, 2),
        _ => throw new ArgumentOutOfRangeException(nameof(bracket), "Bracket must be 3, 4 or 5."),
    };

    /// <summary>Returns the assumed seat odds and archetype profiles for the bracket.
    /// The archetype differences are assumptions informed by playgroup.gg's September 2026
    /// sample of 40,897 multiplayer games, where combo wins averaged 7.2 rounds and combat 8.9.
    /// The sample does not provide bracket-specific odds.</summary>
    public static IReadOnlyList<(PodProfile Profile, double Odds)> ArchetypesForBracket(int bracket) => bracket switch
    {
        3 => BracketThree,
        4 => BracketFour,
        5 => BracketFive,
        _ => throw new ArgumentOutOfRangeException(nameof(bracket), "Bracket must be 3, 4 or 5."),
    };

    private static readonly IReadOnlyList<(PodProfile Profile, double Odds)> BracketThree =
        Array.AsReadOnly<(PodProfile, double)>([
            (new(3, (6, 10, 14), (1, 5), (0, 2), (0, 1), .15, .45, 1.8, 3, PodArchetype.Aggro, 2, true), .35),
            (new(3, (6, 10, 14), (4, 8), (1, 4), (0, 3), .25, .60, .9, 3, PodArchetype.Midrange, 3, true), .35),
            (new(3, (5, 9, 13), (2, 6), (0, 3), (1, 4), .30, .55, .35, 3, PodArchetype.Combo), .15),
            (new(3, (7, 11, 15), (5, 9), (2, 6), (2, 7), .35, .75, .45, 3, PodArchetype.Control), .15),
        ]);

    private static readonly IReadOnlyList<(PodProfile Profile, double Odds)> BracketFour =
        Array.AsReadOnly<(PodProfile, double)>([
            (new(4, (5, 8, 11), (1, 5), (0, 1), (0, 2), .25, .55, 1.6, 2, PodArchetype.Aggro, 2, true), .25),
            (new(4, (5, 8, 11), (4, 8), (1, 3), (0, 5), .35, .70, .8, 2, PodArchetype.Midrange, 3, true), .35),
            (new(4, (4, 7, 10), (2, 6), (0, 2), (1, 6), .40, .65, .3, 2, PodArchetype.Combo), .20),
            (new(4, (6, 9, 12), (5, 9), (2, 5), (3, 9), .45, .85, .4, 2, PodArchetype.Control), .20),
        ]);

    private static readonly IReadOnlyList<(PodProfile Profile, double Odds)> BracketFive =
        Array.AsReadOnly<(PodProfile, double)>([
            (new(5, (4, 7, 11), (1, 4), (0, 1), (0, 6), .40, .70, .8, 2, PodArchetype.Aggro, 2), .05),
            (new(5, (3, 6, 10), (3, 7), (0, 2), (3, 11), .50, .85, .4, 2, PodArchetype.Midrange), .45),
            (new(5, (2, 5, 9), (1, 5), (0, 1), (3, 11), .55, .80, .15, 2, PodArchetype.Combo), .35),
            (new(5, (5, 8, 12), (3, 7), (1, 3), (6, 14), .60, .95, .2, 2, PodArchetype.Control), .15),
        ]);
}
