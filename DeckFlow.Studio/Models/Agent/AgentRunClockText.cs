using System.Globalization;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Models.Agent;

internal static class AgentRunClockText
{
    internal static string? Format(DateTimeOffset? deadline, AgentWorkbenchRunState? state, DateTimeOffset now,
        TimeZoneInfo localTimeZone)
    {
        if (deadline is not { } end)
        {
            return null;
        }

        var endText = FormatLocalTime(end, now, localTimeZone);

        if (HasStopped(state))
        {
            return $"Deadline {endText}";
        }

        if (state == AgentWorkbenchRunState.DeadlineExpired || end <= now)
        {
            return $"Ended {endText}";
        }

        var minutes = (end - now).Ticks / TimeSpan.TicksPerMinute;
        var timeLeft = minutes switch
        {
            >= 60 => FormattableString.Invariant($"{minutes / 60} h {minutes % 60} m left"),
            > 0 => FormattableString.Invariant($"{minutes} m left"),
            _ => "Less than 1 m left"
        };

        return $"{timeLeft} · ends {endText}";
    }

    internal static string FormatLocalTime(DateTimeOffset end, DateTimeOffset now, TimeZoneInfo localTimeZone)
    {
        var localEnd = TimeZoneInfo.ConvertTime(end, localTimeZone);
        var localToday = TimeZoneInfo.ConvertTime(now, localTimeZone).Date;
        return localEnd.ToString(localEnd.Date == localToday ? "HH:mm" : "d MMM HH:mm", CultureInfo.InvariantCulture);
    }

    internal static TimeSpan GetRefreshDelay(DateTimeOffset? deadline, AgentWorkbenchRunState? state, DateTimeOffset now)
    {
        if (deadline is not { } end || end <= now || HasStopped(state) || state == AgentWorkbenchRunState.DeadlineExpired)
        {
            return Timeout.InfiniteTimeSpan;
        }

        var remaining = end - now;
        return remaining < TimeSpan.FromMinutes(1)
            ? remaining
            : TimeSpan.FromTicks(remaining.Ticks % TimeSpan.TicksPerMinute + 1);
    }

    private static bool HasStopped(AgentWorkbenchRunState? state) =>
        state is AgentWorkbenchRunState.Finalized or AgentWorkbenchRunState.BudgetExhausted;
}
