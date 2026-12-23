using DeckFlow.Web.Services.Harvest;

namespace DeckFlow.Web.Tests.Services;

internal sealed class FakeBoardRoleSummaryScheduleStore(DateTimeOffset now, bool enabled, int utcHour) : IBoardRoleSummaryScheduleStore
{
    private BoardRoleSummaryScheduleSnapshot _snapshot = new(enabled, utcHour, null, now);

    public bool FailFirstRead { get; init; }

    public TaskCompletionSource FirstRead { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<BoardRoleSummaryScheduleSnapshot> GetAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = _snapshot;
        if (FirstRead.TrySetResult() && FailFirstRead)
        {
            throw new InvalidOperationException("Schedule unavailable.");
        }

        return Task.FromResult(snapshot);
    }

    public Task SaveAsync(bool enabled, int utcHour, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        _snapshot = new(enabled, utcHour, now, now);
        return Task.CompletedTask;
    }
}
