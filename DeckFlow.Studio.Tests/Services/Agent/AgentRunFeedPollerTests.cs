using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.Tests.Agent;
using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using static DeckFlow.Core.Tests.Agent.AgentRunReaderFixture;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Tests feed timing, cancellation and cursor acknowledgements with a manual clock.</summary>
public sealed class AgentRunFeedPollerTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan SlowInterval = TimeSpan.FromSeconds(30);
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
    public async Task Check_VisibleActiveRun_ArmsThreeSecondTimer()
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

    /// <summary>Uses the slow interval for either independent reason.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Check_HiddenTabOrFinishedRun_ArmsThirtySecondTimer(bool hidden, bool finished)
    {
        using var run = new AgentRunReaderFixture(Deck(100, Card(First)));
        if (finished)
        {
            run.Finish();
        }

        using var poller = CreatePoller(run, (_, _, _) => Task.FromResult(false));
        poller.Start(run.RunGuid, null, 1);
        poller.SetHidden(hidden);

        await poller.CheckNowAsync();

        Assert.True(_clock.IsTimerArmedAt(_clock.GetUtcNow() + SlowInterval));
    }

    /// <summary>Retains the last known finish when the store cannot be read.</summary>
    [Fact]
    public async Task Check_FinishedRunBecomesUnreadable_KeepsThirtySeconds()
    {
        using var run = new AgentRunReaderFixture(Deck(100, Card(First)));
        run.Finish();
        using var poller = CreatePoller(run, (_, _, _) => Task.FromResult(true));
        poller.Start(run.RunGuid, null, 1);
        await poller.CheckNowAsync();

        File.Delete(Path.Combine(run.RunDirectory, "state.json"));
        await poller.CheckNowAsync();

        Assert.True(poller.Status.LastCheckFailed);
        Assert.True(_clock.IsTimerArmedAt(_clock.GetUtcNow() + SlowInterval));
    }

    /// <summary>Does not carry a previous run's finish to a newly started run.</summary>
    [Fact]
    public async Task Start_AfterFinishedRun_ArmsThreeSecondTimer()
    {
        using var run = new AgentRunReaderFixture(Deck(100, Card(First)));
        run.Finish();
        using var poller = CreatePoller(run, (_, _, _) => Task.FromResult(true));
        poller.Start(run.RunGuid, null, 1);
        await poller.CheckNowAsync();
        Assert.True(_clock.IsTimerArmedAt(_clock.GetUtcNow() + SlowInterval));

        poller.Start(Guid.NewGuid(), null, 2);

        Assert.True(_clock.IsTimerArmedAt(_clock.GetUtcNow() + Interval));
    }

    /// <summary>Checks immediately without advancing the clock when the tab returns.</summary>
    [Fact]
    public async Task SetHidden_BackToVisible_ChecksAtOnce()
    {
        using var run = CreateRun();
        var calls = 0;
        using var poller = CreatePoller(run, (_, _, _) =>
        {
            calls++;
            return Task.FromResult(true);
        });
        poller.SetHidden(true);
        poller.Start(run.RunGuid, null, 1);

        poller.SetHidden(false);
        await _clock.WaitForTimerAsync(Interval);

        Assert.Equal(1, calls);
    }

    /// <summary>Queues a check if the in-progress check already read the finished run.</summary>
    [Fact]
    public async Task SetHidden_BackToVisibleAfterTheRead_ChecksAgainAtOnce()
    {
        using var run = new AgentRunReaderFixture(Deck(100, Card(First)));
        run.Finish();
        var entered = Signal();
        var release = Signal();
        var calls = 0;
        using var poller = CreatePoller(run, async (_, _, _) =>
        {
            if (++calls == 1)
            {
                entered.SetResult();
                await release.Task;
            }

            return true;
        });
        poller.SetHidden(true);
        poller.Start(run.RunGuid, null, 1);
        var check = poller.CheckNowAsync();

        await entered.Task;
        try
        {
            poller.SetHidden(false);
            Assert.Equal(1, calls);
        }
        finally
        {
            release.SetResult();
            await check;
        }

        await _clock.WaitForTimerAsync(SlowInterval, count: 2);
        Assert.Equal(2, calls);
    }

    /// <summary>Remembers tab visibility across run starts.</summary>
    [Fact]
    public void SetHidden_BeforeStart_ArmsThirtySecondTimer()
    {
        using var run = CreateRun();
        using var poller = CreatePoller(run, (_, _, _) => Task.FromResult(true));
        poller.SetHidden(true);
        Assert.False(_clock.IsTimerArmedAt(_clock.GetUtcNow() + SlowInterval));

        poller.Start(run.RunGuid, null, 1);
        Assert.True(_clock.IsTimerArmedAt(_clock.GetUtcNow() + SlowInterval));

        poller.Start(Guid.NewGuid(), null, 2);
        Assert.True(_clock.IsTimerArmedAt(_clock.GetUtcNow() + SlowInterval));
    }

    /// <summary>Measures the new delay from the previous check's start.</summary>
    [Fact]
    public async Task SetHidden_WhileTimerIsArmed_MovesTheNextCheckToThirtySeconds()
    {
        using var run = CreateRun();
        var calls = 0;
        using var poller = CreatePoller(run, (_, _, _) =>
        {
            calls++;
            return Task.FromResult(true);
        });
        poller.Start(run.RunGuid, null, 1);
        await poller.CheckNowAsync();

        _clock.Advance(TimeSpan.FromSeconds(1));
        poller.SetHidden(true);
        Assert.False(_clock.IsTimerArmedAt(_clock.GetUtcNow() + TimeSpan.FromSeconds(2)));
        Assert.True(_clock.IsTimerArmedAt(_clock.GetUtcNow() + TimeSpan.FromSeconds(29)));

        _clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(1, calls);

        _clock.Advance(SlowInterval - Interval);
        await _clock.WaitForTimerAsync(SlowInterval);
        Assert.Equal(2, calls);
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
        var followUp = poller.CheckNowAsync();
        Assert.Equal(1, calls);

        release.SetResult();
        await check;
        await followUp;
        Assert.Equal(2, calls);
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

    /// <summary>Coalesces requests and completes them after the new event is delivered.</summary>
    [Fact]
    public async Task CheckNow_WhileCheckIsRunning_RunsOneFollowUpAfterIt()
    {
        using var run = CreateRun();
        var entered = Signal();
        var release = Signal();
        var followUpEntered = Signal();
        var followUpRelease = Signal();
        var pages = new List<AgentRunFeedPage>();
        using var poller = CreatePoller(run, async (_, _, page) =>
        {
            pages.Add(page);
            if (pages.Count == 1)
            {
                entered.SetResult();
                await release.Task;
            }
            else
            {
                followUpEntered.TrySetResult();
                await followUpRelease.Task;
            }

            return true;
        });
        poller.Start(run.RunGuid, null, 1);
        var now = _clock.GetUtcNow();
        var check = poller.CheckNowAsync();
        await entered.Task;
        var proposal = run.Preview(adds: [Card(Second)], removes: [Card(First)]);
        var requests = new[] { poller.CheckNowAsync(), poller.CheckNowAsync(), poller.CheckNowAsync() };
        try
        {
            Assert.Single(pages);
            Assert.All(requests, request => Assert.False(request.IsCompleted));
            release.SetResult();
            await followUpEntered.Task;
            Assert.All(requests, request => Assert.False(request.IsCompleted));
        }
        finally
        {
            release.TrySetResult();
            followUpRelease.TrySetResult();
        }

        await check;
        await Task.WhenAll(requests);
        Assert.Equal(2, pages.Count);
        Assert.Contains(pages[1].Events, entry =>
            entry.Kind == AgentRunFeedEventKind.ProposalStored && entry.PreviewId == proposal.Id);
        Assert.Equal(now, _clock.GetUtcNow());
    }

    /// <summary>Drops requests queued for a stopped or replaced run.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CheckNow_OtherRunStartedBeforeTheFollowUp_DropsIt(bool replace)
    {
        using var run = CreateRun();
        using var other = new AgentRunReaderFixture(Deck(101, Card(First)), root: run.Root, runId: Guid.NewGuid());
        var entered = Signal();
        var release = Signal();
        var reads = 0;
        using var poller = CreatePoller(run, async (_, _, _) =>
        {
            entered.SetResult();
            await release.Task;
            return true;
        }, read: () => reads++);
        poller.Start(run.RunGuid, null, 1);
        var check = poller.CheckNowAsync();
        await entered.Task;
        var followUp = poller.CheckNowAsync();
        try
        {
            if (replace)
            {
                poller.Start(other.RunGuid, null, 2);
            }
            else
            {
                poller.Stop();
            }

            Assert.True(followUp.IsCompletedSuccessfully);
        }
        finally
        {
            release.TrySetResult();
        }

        await check;
        Assert.Equal(1, reads);
    }

    /// <summary>Publishes the time of an unreadable first check.</summary>
    [Fact]
    public async Task Status_FirstCheckFails_ReportsTheFailureWithoutALastSuccess()
    {
        using var run = CreateRun();
        using var poller = CreatePoller(run, (_, _, _) => Task.FromResult(true));
        var published = new List<AgentRunFeedStatus>();
        using var subscription = poller.Subscribe(() => published.Add(poller.Status));
        poller.Start(run.RunGuid, null, 1);
        File.Delete(Path.Combine(run.RunDirectory, "state.json"));

        await poller.CheckNowAsync();

        Assert.Equal(2, published.Count);
        Assert.Equal(_clock.GetUtcNow(), published[1].LastCheck);
        Assert.Null(published[1].LastSuccess);
        Assert.True(published[1].LastCheckFailed);
    }

    /// <summary>Tracks each failed attempt while preserving the last read confirmed by the page.</summary>
    [Fact]
    public async Task Status_FailedRetry_MovesOnlyTheLastCheck()
    {
        using var run = CreateRun();
        DateTimeOffset? readAt = null;
        using var poller = CreatePoller(run, (_, check, _) =>
        {
            readAt = check.ReadAt;
            return Task.FromResult(true);
        });
        poller.Start(run.RunGuid, null, 1);
        await poller.CheckNowAsync();
        Assert.NotNull(readAt);
        Assert.Equal(readAt, poller.Status.LastSuccess);
        File.Delete(Path.Combine(run.RunDirectory, "state.json"));

        var step = TimeSpan.FromSeconds(1);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            _clock.Advance(step);
            await poller.CheckNowAsync();
            Assert.Equal(_clock.GetUtcNow(), poller.Status.LastCheck);
            Assert.Equal(readAt, poller.Status.LastSuccess);
            Assert.True(poller.Status.LastCheckFailed);
        }
    }

    /// <summary>Treats a readable check as failed when the page cannot confirm it.</summary>
    [Fact]
    public async Task Status_CallbackDoesNotConfirm_KeepsTheLastSuccess()
    {
        using var run = CreateRun();
        var confirmed = true;
        using var poller = CreatePoller(run, (_, _, _) => Task.FromResult(confirmed));
        poller.Start(run.RunGuid, null, 1);
        await poller.CheckNowAsync();
        var success = poller.Status.LastSuccess;
        Assert.NotNull(success);

        confirmed = false;
        _clock.Advance(TimeSpan.FromSeconds(1));
        await poller.CheckNowAsync();

        Assert.Equal(success, poller.Status.LastSuccess);
        Assert.Equal(_clock.GetUtcNow(), poller.Status.LastCheck);
        Assert.True(poller.Status.LastCheckFailed);
    }

    /// <summary>Publishes the replacement's reset and drops the older check's result.</summary>
    [Fact]
    public async Task Status_OtherRunStartedDuringCheck_IsEmptyAndDropsTheOldResult()
    {
        using var run = CreateRun();
        using var other = new AgentRunReaderFixture(Deck(101, Card(First)), root: run.Root, runId: Guid.NewGuid());
        var entered = Signal();
        var release = Signal();
        var held = false;
        using var poller = CreatePoller(run, async (_, _, _) =>
        {
            if (held)
            {
                entered.SetResult();
                await release.Task;
            }

            return true;
        });
        var publications = 0;
        using var subscription = poller.Subscribe(() => publications++);
        poller.Start(run.RunGuid, null, 1);
        await poller.CheckNowAsync();
        Assert.NotNull(poller.Status.LastSuccess);
        held = true;
        var check = poller.CheckNowAsync();
        await entered.Task;
        poller.Start(other.RunGuid, null, 2);
        release.SetResult();
        await check;

        Assert.Equal(new AgentRunFeedStatus(null, null, false), poller.Status);
        Assert.Equal(3, publications);
    }

    /// <summary>Publishes an empty status when the open run is stopped.</summary>
    [Fact]
    public async Task Stop_AfterSuccessfulCheck_PublishesAnEmptyStatus()
    {
        using var run = CreateRun();
        using var poller = CreatePoller(run, (_, _, _) => Task.FromResult(true));
        var published = new List<AgentRunFeedStatus>();
        using var subscription = poller.Subscribe(() => published.Add(poller.Status));
        poller.Start(run.RunGuid, null, 1);
        await poller.CheckNowAsync();

        poller.Stop();

        Assert.Equal(3, published.Count);
        Assert.NotNull(published[1].LastSuccess);
        Assert.Equal(new AgentRunFeedStatus(null, null, false), published[2]);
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
