using DeckFlow.Studio.Models.Agent;

namespace DeckFlow.Studio.Tests.Models.Agent;

/// <summary>Checks the formatting of Agent Workbench display text.</summary>
public sealed class AgentDisplayTextTests
{
    /// <summary>Checks whole-second display, including durations beyond a day and below zero.</summary>
    [Theory]
    [InlineData(18_000_000_000L, "0:30:00")]
    [InlineData(44_397_179_359L, "1:13:59")]
    [InlineData(0L, "0:00:00")]
    [InlineData(936_000_000_000L, "26:00:00")]
    [InlineData(-10_000_000L, "0:00:00")]
    public void Format_TimeSpan_ReturnsWholeHoursMinutesAndSeconds(long ticks, string expected)
    {
        Assert.Equal(expected, AgentDisplayText.Format(TimeSpan.FromTicks(ticks)));
    }
}
