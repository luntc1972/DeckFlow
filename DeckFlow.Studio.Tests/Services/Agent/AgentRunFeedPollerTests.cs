using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.Tests.Agent;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using static DeckFlow.Core.Tests.Agent.AgentRunReaderFixture;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Tests feed timing, cancellation and cursor acknowledgements with a manual clock.</summary>
public sealed class AgentRunFeedPollerTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);
    private readonly ManualAgentTimeProvider _clock = new();

    /// <summary>Checks that starting a run schedules the first check without reading immediately.</summary>
    [Fact]
    public async Task Start_NewRun_ArmsTheTimerWithoutAnImmediateCheck()
    {
        using var run = CreateRun();
        var calls = 0;
        using var poller = CreatePoller(run, (_, _, _) =>
        {
            calls++;
            return Task.FromResult(true);
        });
        var now = _clock.GetUtcNow();

        poller.Start(run.RunGuid, null, 1);
        Assert.True(_clock.IsTimerArmedAt(now + Interval));
        _clock.Advance(Interval - TimeSpan.FromTicks(1));
        Assert.Equal(0, calls);

        _clock.Advance(TimeSpan.FromTicks(1));
        await _clock.WaitForTimerAsync(Interval, count: 2);
        Assert.Equal(1, calls);
    }

    /// <summary>Checks that an immediate callback leaves three seconds before the next check.</summary>
    [Fact]
    public async Task Check_AfterCallback_ArmsThreeSecondTimer()
    {
        using var run = CreateRun();
        var armedDuringCallback = true;
        using var poller = CreatePoller(run, (_, _, _) =>
        {
            armedDuringCallback = _clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval);
            return Task.FromResult(true);
        });
        poller.Start(run.RunGuid, null, 1);

        await poller.CheckNowAsync();

        Assert.False(armedDuringCallback);
        Assert.True(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));
    }

    /// <summary>Measures the interval from the start of a slow check.</summary>
    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 0)]
    public async Task Check_SlowCallback_ArmsTheRestOfTheInterval(int callbackSeconds, int remainingSeconds)
    {
        using var run = CreateRun();
        using var poller = CreatePoller(run, (_, _, _) =>
        {
            _clock.Advance(TimeSpan.FromSeconds(callbackSeconds));
            return Task.FromResult(true);
        });
        poller.Start(run.RunGuid, null, 1);

        await poller.CheckNowAsync();

        Assert.True(_clock.IsTimerArmedAt(_clock.GetUtcNow() + TimeSpan.FromSeconds(remainingSeconds)));
    }

    /// <summary>Keeps a second check from starting while the first delivery is pending.</summary>
    [Fact]
    public async Task Check_CallbackStillRunning_DoesNotOverlap()
    {
        using var run = CreateRun();
        var entered = Signal();
        var release = Signal();
        var calls = 0;
        using var poller = CreatePoller(run, async (_, _, _) =>
        {
            calls++;
            entered.TrySetResult();
            await release.Task;
            return true;
        });
        poller.Start(run.RunGuid, null, 1);

        var check = poller.CheckNowAsync();
        await entered.Task;
        _clock.Advance(Interval);
        await poller.CheckNowAsync();
        release.SetResult();
        await check;

        Assert.Equal(1, calls);
    }

    /// <summary>Discards an outstanding read after the poller stops.</summary>
    [Fact]
    public async Task Stop_DuringRead_DropsResult()
    {
        using var run = CreateRun();
        var entered = Signal();
        var release = Signal();
        var delivered = false;
        using var poller = CreatePoller(run, (_, _, _) => Task.FromResult(delivered = true), read: () =>
        {
            entered.SetResult();
            release.Task.GetAwaiter().GetResult();
        });
        poller.Start(run.RunGuid, null, 1);

        var check = poller.CheckNowAsync();
        await entered.Task;
        poller.Stop();
        release.SetResult();
        await check;
        await poller.CheckNowAsync();

        Assert.False(delivered);
        Assert.False(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));
    }

    /// <summary>Logs only the type of a read exception and checks again.</summary>
    [Fact]
    public async Task Check_ReadThrows_ReportsUnreadableAndKeepsPolling()
    {
        using var run = CreateRun();
        var readCount = 0;
        var logger = new CapturingLogger();
        var delivered = new List<AgentRunReadStatus>();
        using var poller = CreatePoller(run, (_, check, _) =>
        {
            delivered.Add(check.Status);
            return Task.FromResult(true);
        }, read: () =>
        {
            if (++readCount == 1)
            {
                throw new InvalidOperationException("Sensitive store path");
            }
        }, logger: logger);
        poller.Start(run.RunGuid, null, 1);

        await poller.CheckNowAsync();
        Assert.Empty(delivered);
        Assert.Contains((LogLevel.Warning, null, "Agent run feed check failed (InvalidOperationException)."), logger.Entries);
        Assert.True(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));
        await poller.CheckNowAsync();

        Assert.Equal(AgentRunReadStatus.Ok, Assert.Single(delivered));
    }

    /// <summary>Retries an unacknowledged feed page with the same cursor.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Check_CallbackDoesNotConfirm_DeliversTheSameEventsAgain(bool callbackThrows)
    {
        using var run = CreateRun();
        var ledger = new AgentRunFeedLedger();
        var baseline = ledger.Read(run.RunGuid, null);
        run.Preview(removes: [Card(First)]);
        var pages = new List<AgentRunFeedPage>();
        using var poller = CreatePoller(run, (_, _, page) =>
        {
            pages.Add(page);
            if (pages.Count == 1 && callbackThrows)
            {
                throw new InvalidOperationException();
            }

            return Task.FromResult(pages.Count > 1);
        }, ledger);
        poller.Start(run.RunGuid, new AgentRunFeedCursor { Epoch = baseline.Epoch, Sequence = baseline.LatestSequence }, 1);

        await poller.CheckNowAsync();
        await poller.CheckNowAsync();
        await poller.CheckNowAsync();

        Assert.Equal(Assert.Single(pages[0].Events), Assert.Single(pages[1].Events));
        Assert.Empty(pages[2].Events);
    }

    /// <summary>Delivers only the generation of the restarted run after stopping an older read.</summary>
    [Fact]
    public async Task Check_StartedAgain_DeliversTheGenerationOfItsStart()
    {
        using var run = CreateRun();
        var entered = Signal();
        var release = Signal();
        var reads = 0;
        var generations = new List<long>();
        using var poller = CreatePoller(run, (generation, _, _) =>
        {
            generations.Add(generation);
            return Task.FromResult(true);
        }, read: () =>
        {
            if (++reads == 1)
            {
                entered.SetResult();
                release.Task.GetAwaiter().GetResult();
            }
        });
        poller.Start(run.RunGuid, null, 10);

        var oldCheck = poller.CheckNowAsync();
        await entered.Task;
        poller.Stop();
        poller.Start(run.RunGuid, null, 11);
        release.SetResult();
        await oldCheck;
        await poller.CheckNowAsync();

        Assert.Equal(11L, Assert.Single(generations));
    }

    private static AgentRunReaderFixture CreateRun() => new(Deck(101, Card(First)));

    private AgentRunFeedPoller CreatePoller(AgentRunReaderFixture run,
        Func<long, AgentRunFeedCheck, AgentRunFeedPage, Task<bool>> deliver,
        AgentRunFeedLedger? ledger = null, Action? read = null, ILogger? logger = null)
    {
        ledger ??= new AgentRunFeedLedger();
        IAgentRunFeed feed = read is null ? ledger : new ObservedFeed(ledger, read);
        return new(new AgentRunFeedProducer(run.CreateReader(), ledger), feed, _clock, logger ?? NullLogger.Instance, deliver);
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class ObservedFeed(IAgentRunFeed inner, Action read) : IAgentRunFeed
    {
        public AgentRunFeedPage Read(Guid runId, AgentRunFeedCursor? after)
        {
            read();
            return inner.Read(runId, after);
        }
    }
}
