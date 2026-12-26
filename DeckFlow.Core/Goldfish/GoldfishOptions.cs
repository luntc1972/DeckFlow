namespace DeckFlow.Core.Goldfish;

/// <summary>Inputs controlling which goldfish simulations run.</summary>
public sealed record GoldfishOptions
{
    /// <summary>Minimum supported number of games in a run.</summary>
    public const int MinimumGames = 100;

    /// <summary>Maximum supported number of games in a run.</summary>
    public const int MaximumGames = 20_000;

    /// <summary>Commander brackets to simulate.</summary>
    public IReadOnlyList<int> Brackets { get; init; } = Array.AsReadOnly<int>([3, 4, 5]);

    /// <summary>Games per scenario, between 100 and 20,000 inclusive.</summary>
    public int Games { get; init; } = 2_000;

    /// <summary>Whether to run the extra solo games for deck health.</summary>
    public bool Health { get; init; }

    /// <summary>Practice and compare learned play in one-deck mode.</summary>
    public bool Learn { get; init; }

    internal int FirstGame { get; init; }

    internal GoldfishLearnSettings? LearnSettings { get; init; }

    /// <summary>Seed for repeatable games and matched opening shuffles.</summary>
    public int Seed { get; init; } = 1;

    /// <summary>Turns added to rival win attempts, or null to compare delays of 0, 2 and 4.</summary>
    public int? RivalDelay { get; init; }

    /// <summary>Optional lineup of three opponent archetypes. Repeats are allowed.</summary>
    public IReadOnlyList<PodArchetype>? Pod { get; init; }
}
