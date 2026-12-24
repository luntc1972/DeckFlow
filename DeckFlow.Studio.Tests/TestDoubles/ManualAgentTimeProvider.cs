namespace DeckFlow.Studio.Tests;

/// <summary>A clock and timer scheduler advanced explicitly by runner tests.</summary>
internal sealed class ManualAgentTimeProvider : TimeProvider
{
    private readonly object _gate = new();
    private readonly List<ManualTimer> _timers = new();
    private readonly List<TimeSpan> _armed = new();
    private TaskCompletionSource _timerAdded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _ticks;

    /// <inheritdoc />
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <summary>Gets or sets the zone used for local time.</summary>
    public TimeZoneInfo Zone { get; set; } = TimeZoneInfo.Utc;

    /// <inheritdoc />
    public override TimeZoneInfo LocalTimeZone => Zone;

    /// <inheritdoc />
    public override long GetTimestamp()
    {
        lock (_gate)
        {
            return _ticks;
        }
    }

    /// <summary>Gets or sets a callback invoked when the UTC clock is read.</summary>
    public Action? OnReadUtcNow { get; set; }

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow()
    {
        OnReadUtcNow?.Invoke();
        return DateTimeOffset.UnixEpoch.AddTicks(GetTimestamp());
    }

    /// <inheritdoc />
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        lock (_gate)
        {
            var timer = new ManualTimer(this, callback, state);
            timer.Change(dueTime, period);
            return timer;
        }
    }

    /// <summary>Waits until the given number of timers have been armed with this delay.</summary>
    public async Task WaitForTimerAsync(TimeSpan dueTime, int count = 1)
    {
        while (true)
        {
            Task next;
            lock (_gate)
            {
                if (_armed.Count(delay => delay == dueTime) >= count)
                {
                    return;
                }

                next = _timerAdded.Task;
            }

            await next;
        }
    }

    /// <summary>Checks whether a live timer is scheduled for the specified UTC time.</summary>
    public bool IsTimerArmedAt(DateTimeOffset dueTime)
    {
        lock (_gate)
        {
            return _timers.Any(timer => timer.Due == (dueTime - DateTimeOffset.UnixEpoch).Ticks);
        }
    }

    /// <summary>Fires the one-shot timer scheduled for the given UTC time without advancing the clock.</summary>
    public void FireOneShotTimerAt(DateTimeOffset dueTime)
    {
        ManualTimer timer;
        lock (_gate)
        {
            timer = Assert.Single(_timers, timer => timer.Due == (dueTime - DateTimeOffset.UnixEpoch).Ticks
                && timer.Period == Timeout.InfiniteTimeSpan);
            timer.Due = long.MaxValue;
        }

        timer.Fire();
    }

    /// <summary>Advances time and invokes callbacks for timers that have become due.</summary>
    public void Advance(TimeSpan elapsed)
    {
        ManualTimer[] due;
        lock (_gate)
        {
            _ticks += elapsed.Ticks;
            due = _timers.Where(timer => timer.Due <= _ticks).OrderBy(timer => timer.Due).ToArray();
            foreach (var timer in due)
            {
                timer.Due = timer.Period > TimeSpan.Zero ? _ticks + timer.Period.Ticks : long.MaxValue;
            }
        }

        foreach (var timer in due)
        {
            timer.Fire();
        }
    }

    private sealed class ManualTimer(ManualAgentTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        private bool _disposed;

        public long Due { get; set; }

        public TimeSpan Period { get; set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (owner._gate)
            {
                if (_disposed)
                {
                    return false;
                }

                if (!owner._timers.Contains(this))
                {
                    owner._timers.Add(this);
                }

                Due = dueTime == Timeout.InfiniteTimeSpan ? long.MaxValue : owner._ticks + dueTime.Ticks;
                Period = period;
                owner._armed.Add(dueTime);
                owner._timerAdded.TrySetResult();
                owner._timerAdded = new(TaskCreationOptions.RunContinuationsAsynchronously);
                return true;
            }
        }

        public void Fire() => callback(state);

        public void Dispose()
        {
            lock (owner._gate)
            {
                _disposed = true;
                owner._timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
