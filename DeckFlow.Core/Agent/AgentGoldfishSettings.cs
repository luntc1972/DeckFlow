namespace DeckFlow.Core.Agent;

/// <summary>The validated estimand and execution settings sealed for a goldfish observation.</summary>
/// <param name="PackageId">The sealed required package identifier.</param>
/// <param name="TrialCount">The exact number of trials.</param>
/// <param name="MaximumTurn">The last turn to simulate.</param>
/// <param name="SeedBlock">The sealed seed used to derive trial seeds.</param>
public sealed record AgentGoldfishSettings(string PackageId, int TrialCount, int MaximumTurn, int SeedBlock)
{
    /// <summary>The sealed package identifier parameter.</summary>
    public const string PackageParameter = "goldfish.package";

    /// <summary>The sealed trial count parameter.</summary>
    public const string TrialsParameter = "goldfish.trials";

    /// <summary>The sealed maximum turn parameter.</summary>
    public const string MaxTurnParameter = "goldfish.maxTurn";

    /// <summary>The name of the sealed seed setting in a rejection.</summary>
    public const string SeedParameter = "seed";

    /// <summary>The smallest accepted trial count.</summary>
    public const int MinimumTrialCount = 2;

    /// <summary>The largest accepted trial count.</summary>
    public const int MaximumTrialCount = 20_000;

    /// <summary>The smallest accepted maximum turn.</summary>
    public const int MinimumTurnLimit = 1;

    /// <summary>The largest accepted maximum turn.</summary>
    public const int MaximumTurnLimit = 20;

    /// <summary>The smallest accepted seed block.</summary>
    public const int MinimumSeedBlock = 0;

    /// <summary>The largest accepted seed block.</summary>
    public const int MaximumSeedBlock = int.MaxValue;
}
