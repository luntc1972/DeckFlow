using DeckFlow.Web.Services.Harvest;

namespace DeckFlow.Web.Tests.Services;

internal sealed class FakeBoardRoleSummaryScheduleStore(BoardRoleSummaryScheduleSnapshot initialSnapshot) : IBoardRoleSummaryScheduleStore
{
    private BoardRoleSummaryScheduleSnapshot _snapshot = initialSnapshot;

    public FakeBoardRoleSummaryScheduleStore(DateTimeOffset now, bool enabled, int utcHour)
        : this(new BoardRoleSummaryScheduleSnapshot(enabled, utcHour, null, now))
    {
    }

    public List<(bool Enabled, int UtcHour)> Saves { get; } = [];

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
        Saves.Add((enabled, utcHour));
        _snapshot = new(enabled, utcHour, now, now);
        return Task.CompletedTask;
    }
}
