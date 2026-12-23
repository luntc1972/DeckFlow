namespace DeckFlow.Studio.Services.Agent;

/// <summary>Sets the CLI output retention limits and process timing defaults.</summary>
/// <remarks>
/// Research Flag 3 selected these defaults. The stdout cap is 40 times the estimated common
/// envelope size, which the lead re-checked in spike S4.
/// </remarks>
internal sealed record AgentCliLimits
{
    /// <summary>Gets the shared default limits.</summary>
    public static AgentCliLimits Default { get; } = new();

    /// <summary>Gets the maximum number of stdout bytes to retain.</summary>
    public int StdoutCapBytes { get; init; } = 4 * 1024 * 1024;

    /// <summary>Gets the maximum number of trailing stderr bytes to retain.</summary>
    public int StderrTailBytes { get; init; } = 16 * 1024;

    /// <summary>Gets the timeout for read-only calls.</summary>
    public TimeSpan ReadOnlyTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Gets the timeout for drafting a run spec.</summary>
    // A draft imports a deck and makes several Scryfall calls, so 30 seconds is too short.
    public TimeSpan DraftTimeout { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>Gets the delay before reporting that the CLI is still running.</summary>
    public TimeSpan StillRunningNotice { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Gets the time allowed to drain the pipes after a process kill.</summary>
    public TimeSpan KillDrainGrace { get; init; } = TimeSpan.FromSeconds(5);
}
