using DeckFlow.Web.Services.Harvest;
using DeckFlow.Web.Tests.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace DeckFlow.Web.Tests.Services;

/// <summary>Verifies that the hosted scheduler stays active while the schedule is disabled.</summary>
public sealed class BoardRoleSummaryScheduleServiceTests
{
    /// <summary>The timer admits the next slot after an initial disabled schedule or read failure.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_InitialReadDisabledOrFails_ReadsEnabledScheduleOnNextTimerTick(bool failFirstRead)
    {
        var now = new DateTimeOffset(2026, 12, 20, 2, 59, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now, useManualTimers: true);
        var store = new FakeBoardRoleSummaryScheduleStore(now, enabled: false, utcHour: 3)
        {
            FailFirstRead = failFirstRead,
        };
        var startedSlot = new TaskCompletionSource<DateTime>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var service = new BoardRoleSummaryScheduleService(
            Options.Create(new BoardRoleSummaryScheduleOptions()),
            store,
            new FakeCategoryKnowledgeStore { IsSupported = true },
            (slot, _) =>
            {
                startedSlot.SetResult(slot);
                return Task.FromResult(HarvestMaintenanceStartResult.Started);
            },
            () => HarvestMaintenanceStatus.Idle,
            NullLogger<BoardRoleSummaryScheduleService>.Instance,
            clock);

        await service.StartAsync(default);
        try
        {
            await store.FirstRead.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(startedSlot.Task.IsCompleted);

            await store.SaveAsync(true, 3, now);
            clock.Advance(TimeSpan.FromMinutes(1));

            Assert.Equal(now.UtcDateTime.AddMinutes(1), await startedSlot.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            await service.StopAsync(default);
        }
    }

    [Theory]
    [InlineData(3, 0)]
    [InlineData(5, 1)]
    public async Task TickAsync_EnableAtOrAfterScheduledHour_WaitsForNextDaysSlot(int enableHour, int minutesUntilTick)
    {
        var enabledAt = new DateTimeOffset(2026, 12, 20, enableHour, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(enabledAt);
        var store = new FakeBoardRoleSummaryScheduleStore(enabledAt, enabled: false, utcHour: 3);
        var starts = new List<DateTime>();
        using var service = new BoardRoleSummaryScheduleService(
            Options.Create(new BoardRoleSummaryScheduleOptions()),
            store,
            new FakeCategoryKnowledgeStore { IsSupported = true },
            (slot, _) =>
            {
                starts.Add(slot);
                return Task.FromResult(HarvestMaintenanceStartResult.Started);
            },
            () => HarvestMaintenanceStatus.Idle,
            NullLogger<BoardRoleSummaryScheduleService>.Instance,
            clock);

        await store.SaveAsync(true, 3, enabledAt);
        clock.Advance(TimeSpan.FromMinutes(minutesUntilTick));
        await service.TickAsync(default);
        Assert.Empty(starts);

        var nextSlot = enabledAt.UtcDateTime.Date.AddDays(1).AddHours(3);
        clock.Advance(nextSlot - clock.GetUtcNow().UtcDateTime);
        await service.TickAsync(default);
        Assert.Equal(nextSlot, Assert.Single(starts));
    }
}
