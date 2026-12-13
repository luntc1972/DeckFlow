namespace DeckFlow.Web.Services.Harvest;

/// <summary>Serializes harvest and maintenance admission through durable reservation on this host.</summary>
public sealed class HarvestAdmissionLock
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    internal async Task<IDisposable> EnterAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Lease(_gate);
    }

    private sealed class Lease(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
