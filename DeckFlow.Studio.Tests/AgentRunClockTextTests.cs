using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;

namespace DeckFlow.Studio.Tests;

/// <summary>Checks countdown precision and local deadline text.</summary>
public sealed class AgentRunClockTextTests
{
    private readonly ManualAgentTimeProvider _clock = new() { Zone = TimeZoneInfo.Utc };

    /// <summary>Checks minute boundaries and expiration without rounding up.</summary>
    [Theory]
    [InlineData(8099, "2 h 14 m left · ends 03:00")]
    [InlineData(3600, "1 h 0 m left · ends 03:00")]
    [InlineData(3599, "59 m left · ends 03:00")]
    [InlineData(60, "1 m left · ends 03:00")]
    [InlineData(59, "Less than 1 m left · ends 03:00")]
    [InlineData(1, "Less than 1 m left · ends 03:00")]
    [InlineData(0, "Ended 03:00")]
    [InlineData(-1, "Ended 03:00")]
    public void Format_ActiveDeadline_RoundsDownOrShowsEnded(int secondsLeft, string expected)
    {
        var deadline = _clock.GetUtcNow().AddHours(3);
        _clock.Advance(TimeSpan.FromHours(3) - TimeSpan.FromSeconds(secondsLeft));

        Assert.Equal(expected, AgentRunClockText.Format(deadline, AgentWorkbenchRunState.Active,
            _clock.GetUtcNow(), _clock.LocalTimeZone));
    }

    /// <summary>Checks the date against the clock's local day.</summary>
    [Theory]
    [InlineData(1, "2 h 0 m left · ends 2 Jan 01:00")]
    [InlineData(3, "2 h 0 m left · ends 03:00")]
    public void Format_UtcAndLocalDaysDiffer_UsesLocalDate(int offset, string expected)
    {
        _clock.Zone = TimeZoneInfo.CreateCustomTimeZone("Test zone", TimeSpan.FromHours(offset), "Test zone", "Test zone");
        _clock.Advance(TimeSpan.FromHours(22));
        var now = _clock.GetUtcNow();

        Assert.Equal(expected, AgentRunClockText.Format(now.AddHours(2), null, now, _clock.LocalTimeZone));
    }

    [Fact]
    public void Format_FrenchCulture_UsesInvariantMonthText()
    {
        var original = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
            var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

            Assert.Equal("Deadline 2 Jan 00:00", AgentRunClockText.Format(now.AddDays(1),
                AgentWorkbenchRunState.Finalized, now, _clock.LocalTimeZone));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = original;
        }
    }

    /// <summary>Checks terminal states with a future deadline.</summary>
    [Theory]
    [InlineData(AgentWorkbenchRunState.Finalized, "Deadline 01:00")]
    [InlineData(AgentWorkbenchRunState.BudgetExhausted, "Deadline 01:00")]
    [InlineData(AgentWorkbenchRunState.DeadlineExpired, "Ended 01:00")]
    public void Format_ReportedTerminalState_OmitsCountdown(AgentWorkbenchRunState state, string expected)
    {
        var now = _clock.GetUtcNow();

        Assert.Equal(expected, AgentRunClockText.Format(now.AddHours(1), state, now, _clock.LocalTimeZone));
    }
}
