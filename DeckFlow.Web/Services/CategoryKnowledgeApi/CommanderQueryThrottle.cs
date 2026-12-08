namespace DeckFlow.Web.Services.CategoryKnowledgeApi;

/// <summary>
/// Caps concurrent commander queries so heavy reads cannot stack up on the 512 MB tier.
/// </summary>
internal sealed class CommanderQueryThrottle
{
    private readonly SemaphoreSlim _slots;
    private readonly TimeSpan _wait;

    /// <summary>
    /// Creates a throttle with <paramref name="slots"/> concurrent slots and a bounded wait.
    /// </summary>
    /// <param name="slots">Queries allowed to run at once.</param>
    /// <param name="wait">How long a caller waits for a slot.</param>
    internal CommanderQueryThrottle(int slots, TimeSpan wait)
    {
        _slots = new SemaphoreSlim(slots, slots);
        _wait = wait;
    }

    /// <summary>Process-wide throttle used by the controller in production.</summary>
    internal static CommanderQueryThrottle Shared { get; } = new(
        CategoryKnowledgeApiLimits.MaxConcurrentCommanderQueries,
        CategoryKnowledgeApiLimits.CommanderQueryWait);

    /// <summary>Waits up to the configured time for a slot; the caller must <see cref="Release"/> on true.</summary>
    internal Task<bool> TryEnterAsync(CancellationToken cancellationToken = default)
        => _slots.WaitAsync(_wait, cancellationToken);

    /// <summary>Returns a slot taken by <see cref="TryEnterAsync"/>.</summary>
    internal void Release() => _slots.Release();
}
