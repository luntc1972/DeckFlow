namespace DeckFlow.Web.Tests;

internal sealed class FakeTimeProvider : TimeProvider
{
    private DateTimeOffset _utcNow;
    private readonly TestDoubles.ManualFlightTimeProvider? _timers;

    public FakeTimeProvider(DateTimeOffset utcNow, bool useManualTimers = false)
    {
        _utcNow = utcNow;
        _timers = useManualTimers ? new TestDoubles.ManualFlightTimeProvider() : null;
    }

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        => _timers?.CreateTimer(callback, state, dueTime, period) ?? base.CreateTimer(callback, state, dueTime, period);

    public void Advance(TimeSpan duration)
    {
        _utcNow = _utcNow.Add(duration);
        _timers?.Advance(duration);
    }
}
