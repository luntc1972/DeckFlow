using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Models.Agent;

internal static class AgentBudgetText
{
    private const decimal LowThreshold = 0.8m;

    internal enum State
    {
        Normal,
        Low,
        Exhausted,
        NotAllowed
    }

    internal static State GetState(AgentBudgetCounter counter) =>
        GetState(counter.Used, counter.Limit, counter.Exhausted);

    internal static State GetDurationState(AgentWorkbenchSnapshot snapshot) =>
        GetState(snapshot.DurationUsed.Ticks, snapshot.DurationLimit.Ticks);

    internal static DateTimeOffset? GetLiveDurationDeadline(AgentWorkbenchSnapshot snapshot) =>
        snapshot.Run.RunState == AgentWorkbenchRunState.Active && snapshot.DurationLimit > TimeSpan.Zero
            ? snapshot.Run.Deadline : null;

    internal static AgentWorkbenchSnapshot WithLiveDuration(AgentWorkbenchSnapshot snapshot, DateTimeOffset? now)
    {
        if (now is not { } time || GetLiveDurationDeadline(snapshot) is not { } deadline)
        {
            return snapshot;
        }

        var remaining = TimeSpan.FromTicks(Math.Clamp((deadline - time).Ticks, 0, snapshot.DurationLimit.Ticks));
        return snapshot with { DurationUsed = snapshot.DurationLimit - remaining, DurationRemaining = remaining };
    }

    /// <summary>Separates counters in the run header.</summary>
    internal const string HeaderSeparator = " · ";

    internal static string FormatHeader(IReadOnlyList<AgentBudgetCounter> counters) =>
        string.Join(HeaderSeparator, FormatHeaderEntries(counters));

    /// <summary>Formats one run header entry per counter in display order.</summary>
    internal static IReadOnlyList<string> FormatHeaderEntries(IReadOnlyList<AgentBudgetCounter> counters) =>
        counters.Select(FormatRemaining).ToArray();

    internal static string FormatCounter(AgentBudgetCounter counter) =>
        GetState(counter) == State.NotAllowed
            ? "Not allowed in this run"
            : $"{counter.Used} / {counter.Limit} used · {counter.Remaining} remaining{Suffix(GetState(counter))}";

    internal static string FormatDuration(AgentWorkbenchSnapshot snapshot) =>
        $"{AgentDisplayText.Format(snapshot.DurationUsed)} / {AgentDisplayText.Format(snapshot.DurationLimit)} used · {AgentDisplayText.Format(snapshot.DurationRemaining)} remaining{Suffix(GetDurationState(snapshot))}";

    private static State GetState(long used, long limit, bool exhausted = false)
    {
        if (limit <= 0)
        {
            return State.NotAllowed;
        }
        if (exhausted || used >= limit)
        {
            return State.Exhausted;
        }
        return used >= limit * LowThreshold ? State.Low : State.Normal;
    }

    private static string FormatRemaining(AgentBudgetCounter counter)
    {
        var label = counter.Label.ToLowerInvariant();
        if (GetState(counter) == State.NotAllowed)
        {
            return $"{label} not allowed";
        }

        if (counter.Remaining == 1)
        {
            label = label switch
            {
                "observations" => "observation",
                "proposals" => "proposal",
                "accepted revisions" => "accepted revision",
                _ => label
            };
        }
        return $"{counter.Remaining} {label} left";
    }

    private static string Suffix(State state) => state switch
    {
        State.Low => " · Low",
        State.Exhausted => " · Exhausted",
        _ => ""
    };
}
