using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Checks the stored run and delivers feed updates for one open Workbench page.</summary>
internal sealed class AgentRunFeedPoller(
    AgentRunFeedProducer producer,
    IAgentRunFeed feed,
    TimeProvider clock,
    ILogger logger,
    Func<long, AgentRunFeedCheck, AgentRunFeedPage, Task<bool>> deliver) : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);
    private readonly object _gate = new();
    private ITimer? _timer;
    private long _version;
    private long _arm;
    private Guid? _runId;
    private AgentRunFeedCursor? _cursor;
    private long _generation;
    private bool _checking;
    private bool _timerElapsed;
    private bool _disposed;

    internal void Start(Guid runId, AgentRunFeedCursor? cursor, long generation)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            Stop();
            _runId = runId;
            _cursor = cursor;
            _generation = generation;
            Arm(Interval);
        }
    }

    internal void Stop()
    {
        lock (_gate)
        {
            _version++;
            _runId = null;
            _cursor = null;
            _timerElapsed = false;
            _timer?.Dispose();
            _timer = null;
        }
    }

    internal Task CheckNowAsync() => CheckAsync();

    private void Arm(TimeSpan delay)
    {
        var arm = ++_arm;
        _timer = clock.CreateTimer(state => _ = CheckAsync(arm), null, delay, Timeout.InfiniteTimeSpan);
    }

    private async Task CheckAsync(long? arm = null)
    {
        Guid runId;
        AgentRunFeedCursor? cursor;
        long generation;
        long version;
        long started;
        lock (_gate)
        {
            if (_runId is not { } current || (arm.HasValue && (arm != _arm || _timer is null)))
            {
                return;
            }

            if (_checking)
            {
                _timerElapsed |= arm.HasValue;
                return;
            }

            _timer?.Dispose();
            _timer = null;
            _checking = true;
            runId = current;
            cursor = _cursor;
            generation = _generation;
            version = _version;
            started = clock.GetTimestamp();
        }

        try
        {
            var (check, page) = await Task.Run(() =>
            {
                var result = producer.Check(runId);
                return (result, result.Status == AgentRunReadStatus.Ok ? feed.Read(runId, cursor) : null);
            }).ConfigureAwait(false);

            lock (_gate)
            {
                if (version != _version || page is null)
                {
                    return;
                }
            }

            if (await deliver(generation, check, page).ConfigureAwait(false))
            {
                lock (_gate)
                {
                    if (version == _version)
                    {
                        _cursor = new AgentRunFeedCursor { Epoch = page.Epoch, Sequence = page.LatestSequence };
                    }
                }
            }
        }
        catch (Exception exception)
        {
            logger.LogWarning("Agent run feed check failed ({ExceptionType}).", exception.GetType().Name);
        }
        finally
        {
            lock (_gate)
            {
                _checking = false;
                if (version == _version)
                {
                    var remaining = Interval - clock.GetElapsedTime(started);
                    Arm(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
                }
                else if (_timerElapsed)
                {
                    _timerElapsed = false;
                    _timer?.Dispose();
                    Arm(TimeSpan.Zero);
                }
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Stop();
        }
    }
}
