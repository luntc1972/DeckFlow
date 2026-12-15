namespace DeckFlow.Web.Services.Harvest;

/// <summary>Configures the nightly PostgreSQL board-role summary rebuild.</summary>
public sealed class BoardRoleSummaryScheduleOptions
{
    /// <summary>Names the configuration section for the nightly rebuild.</summary>
    public const string SectionName = "Harvest:BoardRoleSummary";

    /// <summary>Enables automatic nightly rebuilds when PostgreSQL is configured.</summary>
    public bool Enabled { get; init; }
    /// <summary>Sets the UTC hour when a new nightly rebuild slot begins.</summary>
    public int UtcHour { get; init; } = 3;
    /// <summary>Sets the retry delay after a refusal, a failed start, or an unsuccessful rebuild.</summary>
    public int RetryDelayMinutes { get; init; } = 15;
}
