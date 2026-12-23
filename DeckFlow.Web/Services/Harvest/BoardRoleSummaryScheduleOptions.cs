namespace DeckFlow.Web.Services.Harvest;

/// <summary>Configures the initial nightly rebuild schedule and the runtime retry delay.</summary>
public sealed class BoardRoleSummaryScheduleOptions
{
    /// <summary>Names the configuration section for the nightly rebuild.</summary>
    public const string SectionName = "Harvest:BoardRoleSummary";

    /// <summary>Gets whether the initial database schedule enables nightly rebuilds.</summary>
    public bool Enabled { get; init; }
    /// <summary>Gets the UTC hour used to seed the database schedule.</summary>
    public int UtcHour { get; init; } = 3;
    /// <summary>Sets the retry delay after a refusal, a failed start, or an unsuccessful rebuild.</summary>
    public int RetryDelayMinutes { get; init; } = 15;
}
