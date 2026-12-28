using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;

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
    private static readonly TimeSpan SlowInterval = TimeSpan.FromSeconds(30);
    private readonly object _gate = new();
    private ITimer? _timer;
    private long _version;
    private long _arm;
    private Guid? _runId;
    private AgentRunFeedCursor? _cursor;
    private long _generation;
    private long _lastStarted;
    private bool _hidden;
    private bool _finished;
    private bool _checking;
    private bool _timerElapsed;
    private bool _disposed;
    private TaskCompletionSource? _pendingFollowUp;
    private TaskCompletionSource? _activeFollowUp;
    private AgentRunFeedStatus _status = new(null, null, false);
    private event Action? StatusChanged;

    internal AgentRunFeedStatus Status
    {
        get
        {
            lock (_gate)
            {
                return _status;
            }
        }
    }

    internal IDisposable Subscribe(Action changed)
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                StatusChanged += changed;
            }
        }

        return new Subscription(this, changed);
    }

    internal void Start(Guid runId, AgentRunFeedCursor? cursor, long generation)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            Reset();
            _runId = runId;
            _cursor = cursor;
            _generation = generation;
            _lastStarted = clock.GetTimestamp();
            ArmNextCheck();
            StatusChanged?.Invoke();
        }
    }

    internal void Stop()
    {
        lock (_gate)
        {
            Reset();
            StatusChanged?.Invoke();
        }
    }

    private void Reset()
    {
        _version++;
        _runId = null;
        _cursor = null;
        _finished = false;
        _timerElapsed = false;
        _timer?.Dispose();
        _timer = null;
        _pendingFollowUp?.TrySetResult();
        _pendingFollowUp = null;
        _activeFollowUp?.TrySetResult();
        _activeFollowUp = null;
        _status = new(null, null, false);
    }

    // A delivery callback must not await this task: the follow-up starts after delivery finishes.
    internal Task CheckNowAsync() => CheckAsync();

    internal void SetHidden(bool hidden)
    {
        lock (_gate)
        {
            if (_disposed || _hidden == hidden)
            {
                return;
            }

            _hidden = hidden;
            if (_runId is null)
            {
                return;
            }

            if (!hidden)
            {
                _ = CheckNowAsync();
            }
            else if (!_finished && _timer is not null)
            {
                _timerElapsed = false;
                ArmNextCheck();
            }
        }
    }

    private void ArmNextCheck()
    {
        var interval = _hidden || _finished ? SlowInterval : Interval;
        var remaining = interval - clock.GetElapsedTime(_lastStarted);
        Arm(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
    }

    private void Arm(TimeSpan delay)
    {
        _timer?.Dispose();
        var arm = ++_arm;
        _timer = clock.CreateTimer(state => _ = CheckAsync(arm), null, delay, Timeout.InfiniteTimeSpan);
    }

    private Task CheckAsync(long? arm = null)
    {
        lock (_gate)
        {
            if (_runId is not { } current || (arm.HasValue && (arm != _arm || _timer is null)))
            {
                return Task.CompletedTask;
            }

            if (_checking)
            {
                if (arm.HasValue)
                {
                    _timerElapsed = true;
                    return Task.CompletedTask;
                }

                _pendingFollowUp ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
                return _pendingFollowUp.Task;
            }

            _timer?.Dispose();
            _timer = null;
            _checking = true;
            _lastStarted = clock.GetTimestamp();
            return RunCheckAsync(current, _cursor, _generation, _version, clock.GetUtcNow());
        }
    }

    private async Task RunCheckAsync(Guid runId, AgentRunFeedCursor? cursor, long generation, long version,
        DateTimeOffset checkedAt)
    {
        DateTimeOffset? success = null;
        bool? finished = null;
        try
        {
            var (check, page) = await Task.Run(() =>
            {
                var result = producer.Check(runId);
                if (result.Status != AgentRunReadStatus.Ok)
                {
                    return (result, (AgentRunFeedPage?)null);
                }

                finished = result.IsFinished;
                return (result, feed.Read(runId, cursor));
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
                        success = check.ReadAt;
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
                if (version == _version)
                {
                    _finished = finished ?? _finished;
                    _status = new(checkedAt, success ?? _status.LastSuccess, !success.HasValue);
                    StatusChanged?.Invoke();
                }

                _activeFollowUp?.TrySetResult();
                _activeFollowUp = _pendingFollowUp;
                _pendingFollowUp = null;
                _checking = false;
                if (_activeFollowUp is not null)
                {
                    _timerElapsed = false;
                    _ = CheckAsync();
                }
                else if (version == _version)
                {
                    ArmNextCheck();
                }
                else if (_timerElapsed)
                {
                    _timerElapsed = false;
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
            StatusChanged = null;
            Reset();
        }
    }

    private sealed class Subscription(AgentRunFeedPoller poller, Action changed) : IDisposable
    {
        private AgentRunFeedPoller? _poller = poller;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _poller, null) is { } owner)
            {
                lock (owner._gate)
                {
                    owner.StatusChanged -= changed;
                }
            }
        }
    }
}
