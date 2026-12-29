using DeckFlow.Studio.Extensions;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Tests admission, release, completion callbacks, and singleton registration.</summary>
public sealed class AgentCliInFlightRegistryTests
{
    /// <summary>An available key returns the reservation for the supplied call.</summary>
    [Fact]
    public void TryBegin_UnoccupiedKey_ReturnsReservation()
    {
        var registry = new AgentCliInFlightRegistry();
        var call = CreateCall();

        using var reservation = registry.TryBegin(call, out _);

        Assert.NotNull(reservation);
        Assert.Same(call, reservation.Call);
    }

    /// <summary>A duplicate receives the operation ID of the existing call.</summary>
    [Fact]
    public void TryBegin_OccupiedKey_ReturnsRunningOperationId()
    {
        var registry = new AgentCliInFlightRegistry();
        var call = CreateCall();
        using var reservation = registry.TryBegin(call, out _);

        using var duplicate = registry.TryBegin(call with { OperationId = Guid.NewGuid() }, out var runningOperationId);

        Assert.NotNull(reservation);
        Assert.Null(duplicate);
        Assert.Equal(call.OperationId, runningOperationId);
    }

    /// <summary>Changing either part of the key allows a separate admission.</summary>
    [Fact]
    public void TryBegin_DifferentCommandOrRun_ReturnsReservations()
    {
        var registry = new AgentCliInFlightRegistry();
        var call = CreateCall();
        using var first = registry.TryBegin(call, out _);

        using var differentCommand = registry.TryBegin(call with { Command = "feedback" }, out _);
        using var differentRun = registry.TryBegin(call with { RunId = Guid.NewGuid() }, out _);

        Assert.NotNull(first);
        Assert.NotNull(differentCommand);
        Assert.NotNull(differentRun);
    }

    /// <summary>Verifies both decision orders share one slot and report the admitted command.</summary>
    [Theory]
    [InlineData("apply", "reject")]
    [InlineData("reject", "apply")]
    public void TryBegin_ApplyAndRejectOfSameRun_ShareOneSlot(string firstCommand, string secondCommand)
    {
        var registry = new AgentCliInFlightRegistry();
        var call = CreateCall() with { Command = firstCommand };
        using var first = registry.TryBegin(call, out _);

        using var second = registry.TryBegin(
            call with { Command = secondCommand, OperationId = Guid.NewGuid() }, out var runningOperationId);

        Assert.NotNull(first);
        Assert.Null(second);
        Assert.Equal(call.OperationId, runningOperationId);
        Assert.Equal(firstCommand, Assert.Single(registry.Running(call.RunId)).Command);
    }

    /// <summary>Verifies the shared slot leaves other commands and runs independent.</summary>
    [Fact]
    public void TryBegin_DecisionAndOtherCommandOfSameRun_ReturnsReservations()
    {
        var registry = new AgentCliInFlightRegistry();
        var call = CreateCall() with { Command = "apply" };
        using var apply = registry.TryBegin(call, out _);
        using var feedback = registry.TryBegin(call with { Command = "feedback" }, out _);
        using var otherRun = registry.TryBegin(call with { RunId = Guid.NewGuid() }, out _);

        Assert.NotNull(apply);
        Assert.NotNull(feedback);
        Assert.NotNull(otherRun);
    }

    /// <summary>Verifies releasing either decision frees the shared slot.</summary>
    [Theory]
    [InlineData("apply", "reject")]
    [InlineData("reject", "apply")]
    public void Release_Decision_AllowsOtherDecision(string firstCommand, string secondCommand)
    {
        var registry = new AgentCliInFlightRegistry();
        var call = CreateCall() with { Command = firstCommand };
        var first = registry.TryBegin(call, out _);
        Assert.NotNull(first);

        first.Dispose();

        using var second = registry.TryBegin(call with { Command = secondCommand }, out _);
        Assert.NotNull(second);
        Assert.Equal(secondCommand, Assert.Single(registry.Running(call.RunId)).Command);
    }

    /// <summary>A stale handle cannot release a replacement admission for the same key.</summary>
    [Fact]
    public void Release_StaleReservationAfterKeyReused_LeavesNewReservation()
    {
        var registry = new AgentCliInFlightRegistry();
        var call = CreateCall();
        var first = registry.TryBegin(call, out _);
        Assert.NotNull(first);

        first.Dispose();
        Assert.Empty(registry.Running(call.RunId));

        // Reuse the whole call to rule out release by either operation ID or value equality.
        using var replacement = registry.TryBegin(call, out _);
        Assert.NotNull(replacement);
        Assert.NotSame(first, replacement);

        first.Dispose();

        Assert.Same(call, Assert.Single(registry.Running(call.RunId)));
    }

    /// <summary>Two calls sharing an operation ID can each be released independently.</summary>
    [Fact]
    public void Release_TwoReservationsShareOperationId_RemovesOnlyItsOwn()
    {
        var registry = new AgentCliInFlightRegistry();
        var call = CreateCall();
        var other = call with { Command = "feedback" };
        var first = registry.TryBegin(call, out _);
        var second = registry.TryBegin(other, out _);
        Assert.NotNull(first);
        Assert.NotNull(second);

        first.Dispose();
        Assert.Same(other, Assert.Single(registry.Running(call.RunId)));

        second.Dispose();
        Assert.Empty(registry.Running(call.RunId));
    }

    /// <summary>The running snapshot contains only the requested run in start order.</summary>
    [Fact]
    public void Running_MixedRunsAndStartTimes_ReturnsRequestedRunInStartOrder()
    {
        var registry = new AgentCliInFlightRegistry();
        var first = CreateCall();
        var second = first with { Command = "feedback", StartedAt = first.StartedAt.AddSeconds(1) };
        using var secondReservation = registry.TryBegin(second, out _);
        using var unrelated = registry.TryBegin(CreateCall(), out _);
        using var firstReservation = registry.TryBegin(first, out _);

        Assert.Collection(registry.Running(first.RunId),
            call => Assert.Same(first, call),
            call => Assert.Same(second, call));
    }

    /// <summary>Completion is run-specific and observed once after removal, until unsubscribed.</summary>
    [Fact]
    public void Release_SubscribedRun_NotifiesOnceAfterRemoval()
    {
        var registry = new AgentCliInFlightRegistry();
        var call = CreateCall();
        var notifications = new List<(AgentCliInFlightCall Ended, IReadOnlyList<AgentCliInFlightCall> Running)>();
        var subscription = registry.SubscribeCompleted(call.RunId,
            ended => notifications.Add((ended, registry.Running(call.RunId))));
        var reservation = registry.TryBegin(call, out _);
        var unrelated = registry.TryBegin(CreateCall(), out _);
        Assert.NotNull(reservation);
        Assert.NotNull(unrelated);

        unrelated.Dispose();
        Assert.Empty(notifications);

        reservation.Dispose();
        reservation.Dispose();
        var notification = Assert.Single(notifications);
        Assert.Same(call, notification.Ended);
        Assert.Empty(notification.Running);

        subscription.Dispose();
        var replacement = registry.TryBegin(call, out _);
        Assert.NotNull(replacement);
        replacement.Dispose();
        Assert.Single(notifications);
    }

    /// <summary>Verifies a callback can wait for another thread to acquire the registry lock.</summary>
    [Fact]
    public void Release_CallbackReadsFromAnotherThread_AllowsRegistryAccessBeforeCallbackReturns()
    {
        var registry = new AgentCliInFlightRegistry();
        var call = CreateCall();
        IReadOnlyList<AgentCliInFlightCall>? running = null;
        using var subscription = registry.SubscribeCompleted(call.RunId, _ =>
        {
            running = RunOnAnotherThread(() => registry.Running(call.RunId));
        });
        var reservation = registry.TryBegin(call, out _);
        Assert.NotNull(reservation);

        reservation.Dispose();

        Assert.NotNull(running);
        Assert.Empty(running);
    }

    /// <summary>A failing callback leaves release and other callbacks intact.</summary>
    [Fact]
    public void Release_SubscriberThrows_StillReleasesAndNotifiesOthers()
    {
        var registry = new AgentCliInFlightRegistry();
        var call = CreateCall();
        using var throwing = registry.SubscribeCompleted(call.RunId, _ => throw new InvalidOperationException());
        var notifications = new List<AgentCliInFlightCall>();
        using var recording = registry.SubscribeCompleted(call.RunId, notifications.Add);
        var reservation = registry.TryBegin(call, out _);
        Assert.NotNull(reservation);

        reservation.Dispose();

        Assert.Empty(registry.Running(call.RunId));
        Assert.Same(call, Assert.Single(notifications));
    }

    /// <summary>Only one of sixteen concurrent attempts wins admission.</summary>
    [Fact]
    public async Task TryBegin_SixteenThreadsCompeteForSameKey_AdmitsExactlyOne()
    {
        const int threadCount = 16;
        var registry = new AgentCliInFlightRegistry();
        var call = CreateCall();
        using var start = new Barrier(threadCount);
        var attempts = Enumerable.Range(0, threadCount)
            .Select(_ => Task.Factory.StartNew(() =>
            {
                var contender = call with { OperationId = Guid.NewGuid() };
                start.SignalAndWait();
                var reservation = registry.TryBegin(contender, out var runningOperationId);
                return (Reservation: reservation, RunningOperationId: runningOperationId);
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default))
            .ToArray();

        var results = await Task.WhenAll(attempts);

        using var winner = Assert.Single(results, result => result.Reservation is not null).Reservation;
        Assert.NotNull(winner);
        Assert.All(results.Where(result => result.Reservation is null),
            result => Assert.Equal(winner.Call.OperationId, result.RunningOperationId));
    }

    /// <summary>The process starter and registry are shared across service scopes.</summary>
    [Fact]
    public void AddAgentWorkbench_TwoScopesShareServices_ResolvesSameSingletons()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddAgentWorkbench();
        using var provider = services.BuildServiceProvider();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        Assert.Same(first.ServiceProvider.GetRequiredService<AgentCliInFlightRegistry>(),
            second.ServiceProvider.GetRequiredService<AgentCliInFlightRegistry>());
        Assert.Same(first.ServiceProvider.GetRequiredService<IAgentCliProcessStarter>(),
            second.ServiceProvider.GetRequiredService<IAgentCliProcessStarter>());
    }

    private static T RunOnAnotherThread<T>(Func<T> action) =>
        Task.Run(action).WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();

    private static AgentCliInFlightCall CreateCall() =>
        new(Guid.NewGuid(), Guid.NewGuid(), "observe", DateTimeOffset.UnixEpoch);
}
