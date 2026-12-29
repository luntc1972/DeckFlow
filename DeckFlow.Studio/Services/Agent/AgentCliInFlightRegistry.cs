namespace DeckFlow.Studio.Services.Agent;

/// <summary>Tracks in-flight CLI calls across Studio scopes.</summary>
public sealed class AgentCliInFlightRegistry
{
    private readonly object _gate = new();
    private readonly Dictionary<(Guid RunId, string Command), AgentCliInFlightReservation> _running = new();
    private readonly List<CompletionSubscription> _subscriptions = new();

    /// <summary>Creates an empty in-flight registry.</summary>
    public AgentCliInFlightRegistry()
    {
    }

    // The registry outlives every Blazor circuit. D-12 offers no idempotency, so a second
    // circuit must never start the same mutation while the first is running.
    internal AgentCliInFlightReservation? TryBegin(AgentCliInFlightCall call, out Guid runningOperationId)
    {
        lock (_gate)
        {
            var key = SlotKey(call);
            if (_running.TryGetValue(key, out var existing))
            {
                runningOperationId = existing.Call.OperationId;
                return null;
            }

            var reservation = new AgentCliInFlightReservation(this, call);
            _running.Add(key, reservation);
            runningOperationId = default;
            return reservation;
        }
    }

    /// <summary>Returns a snapshot of the run's in-flight calls ordered by start time.</summary>
    public IReadOnlyList<AgentCliInFlightCall> Running(Guid runId)
    {
        lock (_gate)
        {
            return _running.Values
                .Select(reservation => reservation.Call)
                .Where(call => call.RunId == runId)
                .OrderBy(call => call.StartedAt)
                .ToArray();
        }
    }

    /// <summary>Subscribes to the run's completions until the returned subscription is disposed.</summary>
    /// <param name="runId">The run to observe.</param>
    /// <param name="onCompleted">The callback invoked after an admitted call is removed.</param>
    /// <returns>The disposable subscription.</returns>
    public IDisposable SubscribeCompleted(Guid runId, Action<AgentCliInFlightCall> onCompleted)
    {
        ArgumentNullException.ThrowIfNull(onCompleted);
        var subscription = new CompletionSubscription(this, runId, onCompleted);
        lock (_gate)
        {
            _subscriptions.Add(subscription);
        }

        return subscription;
    }

    internal void Release(AgentCliInFlightReservation reservation)
    {
        var call = reservation.Call;
        CompletionSubscription[] subscriptions;
        lock (_gate)
        {
            var key = SlotKey(call);
            // The handle identifies the exact admission because callers can reuse operation IDs.
            if (!_running.TryGetValue(key, out var current) || !ReferenceEquals(current, reservation))
            {
                return;
            }

            _running.Remove(key);
            subscriptions = _subscriptions.Where(subscription => subscription.RunId == call.RunId).ToArray();
        }

        foreach (var subscription in subscriptions)
        {
            try
            {
                subscription.Notify(call);
            }
            catch (Exception)
            {
                // Subscribers handle their own failures so remaining subscribers still receive the completion.
            }
        }
    }

    private static (Guid RunId, string Command) SlotKey(AgentCliInFlightCall call) =>
        (call.RunId, call.Command is "apply" or "reject" ? "apply" : call.Command);

    private sealed class CompletionSubscription(
        AgentCliInFlightRegistry registry,
        Guid runId,
        Action<AgentCliInFlightCall> onCompleted) : IDisposable
    {
        private Action<AgentCliInFlightCall>? _onCompleted = onCompleted;

        public Guid RunId { get; } = runId;

        public void Notify(AgentCliInFlightCall call) => Volatile.Read(ref _onCompleted)?.Invoke(call);

        public void Dispose()
        {
            Interlocked.Exchange(ref _onCompleted, null);
            lock (registry._gate)
            {
                registry._subscriptions.Remove(this);
            }
        }
    }
}
