using System.Collections.Concurrent;
using System.ComponentModel;
using System.Text;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using FakeProcess = DeckFlow.Studio.Tests.FakeAgentCliProcessStarter.FakeProcess;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Verifies caller outcomes, admission, and process ownership.</summary>
public sealed class AgentCliRunnerTests : IDisposable
{
    private static readonly string PreviewId = new('a', 64);
    private static readonly string PreviewHash = new('b', 64);
    private static readonly TimeSpan HangLimit = TimeSpan.FromSeconds(15);
    private static readonly AgentCliLimits Limits = AgentCliLimits.Default;
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
    private readonly FakeAgentCliProcessStarter _starter = new();
    private readonly ManualAgentTimeProvider _clock = new();
    private readonly AgentCliInFlightRegistry _registry = new();
    private readonly RecordingLogger _logger = new();
    private readonly ServiceProvider _options = new ServiceCollection().AddOptions().BuildServiceProvider();

    /// <summary>Verifies invalid CLI configuration prevents starting a process.</summary>
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(true, "relative")]
    public async Task RunAsync_InvalidPrerequisite_ReturnsFailedToStart(bool cliExists, string? invalidRoot)
    {
        var runner = CreateRunner(cliExists, useDefaultRoot: false, root: invalidRoot);
        var result = await Within(runner.RunAsync(Invocation()));

        Assert.Equal(AgentCliCompletion.FailedToStart, result.Completion);
        Assert.False(string.IsNullOrWhiteSpace(result.StartProblem));
        Assert.Empty(_starter.Calls);
    }

    /// <summary>Verifies a pre-cancelled call starts no process for either call kind.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_PreCancelledCaller_DoesNotStart(bool mutating)
    {
        var runner = CreateRunner();
        var invocation = Invocation(mutating);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Within(runner.RunAsync(invocation, new CancellationToken(canceled: true))));

        Assert.Empty(_starter.Calls);
        Assert.Empty(_registry.Running(invocation.RunId!.Value));
    }

    /// <summary>Verifies cancellation at admission releases the reservation before start.</summary>
    [Fact]
    public async Task RunAsync_MutatingCallerCancelsAtAdmission_ReleasesReservationWithoutStarting()
    {
        using var cancellation = new CancellationTokenSource();
        var runner = CreateRunner();
        var invocation = Invocation(mutating: true);
        var released = CompletionSignal();
        using var subscription = _registry.SubscribeCompleted(invocation.RunId!.Value, entry => released.TrySetResult(entry));
        _clock.OnReadUtcNow = cancellation.Cancel;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Within(runner.RunAsync(invocation, cancellation.Token)));

        Assert.Equal(invocation.OperationId, (await Within(released.Task)).OperationId);
        Assert.Empty(_registry.Running(invocation.RunId!.Value));
        Assert.Empty(_starter.Calls);
    }

    /// <summary>Verifies read-only exit metadata, captured output, and start information.</summary>
    [Fact]
    public async Task RunAsync_ReadOnlyExit_ReturnsCapturedResult()
    {
        var runner = CreateRunner();
        var stdout = new byte[Limits.StdoutCapBytes + 1];
        stdout[0] = 42;
        var stderr = new string('x', Limits.StderrTailBytes) + "tail";
        var process = Queue(new FakeProcess(stdout, Encoding.UTF8.GetBytes(stderr)) { ExitCode = 3 });
        var invocation = Invocation();
        var call = runner.RunAsync(invocation);
        await Within(_starter.NextStartAsync());
        await Within(process.StdinClosed);
        Assert.Empty(process.StdinBytes);
        _clock.Advance(TimeSpan.FromSeconds(1));
        process.Exit();

        var result = await Within(call);
        Assert.Equal(AgentCliCompletion.Exited, result.Completion);
        Assert.Equal(invocation.OperationId, result.OperationId);
        Assert.Equal(3, result.ExitCode);
        Assert.Equal(stdout[..Limits.StdoutCapBytes], result.Stdout);
        Assert.True(result.StdoutTruncated);
        Assert.Equal(stderr[^Limits.StderrTailBytes..], result.StderrTail);
        Assert.Equal(TimeSpan.FromSeconds(1), result.Duration);
        var cliPath = Path.Combine(_directory.FullName, AgentCliLocator.DefaultFileName);
        Assert.Equal(cliPath, result.CliPath);
        var start = Assert.Single(_starter.Calls);
        Assert.Equal(cliPath, start.FileName);
        Assert.Equal(invocation.Arguments.ToArray(), start.ArgumentList.ToArray());
        Assert.Equal(_directory.FullName, start.Environment[IAgentHostEnvironment.RunRootVariable]);
        Assert.Equal(1, process.DisposeCount);
        Assert.Equal(0, process.KillCount);
        Assert.True(process.OutputRead.IsCompletedSuccessfully);
    }

    /// <summary>Verifies the read-only deadline returns after the grace period with pipes open.</summary>
    [Fact]
    public async Task ReadOnlyTimeout_StreamsNeverClose_ReturnsTimedOutWithinGrace()
    {
        var runner = CreateRunner();
        var process = Queue(new FakeProcess { KeepStreamsOpenOnKill = true });
        var timeout = TimeSpan.FromSeconds(11);
        var call = runner.RunAsync(Invocation() with { Timeout = timeout });
        await ReachGraceAsync(process, timeout);

        Assert.False(call.IsCompleted);
        _clock.Advance(Limits.KillDrainGrace);
        Assert.Equal(AgentCliCompletion.TimedOut, (await Within(call)).Completion);
        Assert.Equal(1, process.KillCount);
        await Within(process.Disposed);
    }

    /// <summary>Verifies the process is disposed once when its output pipes outlive the grace period.</summary>
    [Fact]
    public async Task RunAsync_ReadOnlyTimeoutStreamsNeverClose_DisposesProcessOnceAfterGrace()
    {
        var runner = CreateRunner();
        var process = Queue(new FakeProcess { KeepStreamsOpenOnKill = true });
        var call = runner.RunAsync(Invocation());
        await ReachGraceAsync(process, Limits.ReadOnlyTimeout);

        Assert.Equal(0, process.DisposeCount);
        Assert.False(process.OutputRead.IsCompleted);
        _clock.Advance(Limits.KillDrainGrace);
        Assert.Equal(AgentCliCompletion.TimedOut, (await Within(call)).Completion);
        await Within(process.Disposed);
        await Within(process.OutputRead);
        Assert.Equal(1, process.DisposeCount);
    }

    /// <summary>Verifies disposal ends a pending stdin write after the read-only grace period.</summary>
    [Fact]
    public async Task RunAsync_ReadOnlyStdinWriteStaysPending_ReturnsTimedOutAndDisposesProcess()
    {
        var runner = CreateRunner();
        var process = Queue(new FakeProcess { KeepStdinPendingUntilDispose = true });
        var call = runner.RunAsync(Invocation() with { Stdin = [1, 2, 3] });
        await ReachGraceAsync(process, Limits.ReadOnlyTimeout);

        Assert.False(process.StdinWriteEnded.IsCompleted);
        _clock.Advance(Limits.KillDrainGrace);
        Assert.Equal(AgentCliCompletion.TimedOut, (await Within(call)).Completion);
        await Within(process.StdinWriteEnded);
        Assert.Equal(1, process.KillCount);
        Assert.Equal(1, process.DisposeCount);
    }

    /// <summary>Verifies caller cancellation kills a read-only child and propagates cancellation.</summary>
    [Fact]
    public async Task RunAsync_ReadOnlyCallerCancels_KillsAndThrows()
    {
        using var cancellation = new CancellationTokenSource();
        var runner = CreateRunner();
        var process = Queue(new FakeProcess());
        var call = runner.RunAsync(Invocation(), cancellation.Token);
        await Within(_starter.NextStartAsync());
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Within(call));
        await Within(process.Disposed);
        Assert.Equal(1, process.KillCount);
        Assert.Equal(1, process.DisposeCount);
    }

    /// <summary>Verifies a failed kill is logged without replacing the timeout outcome.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_ReadOnlyKillThrowsAtDeadline_LogsAndReturnsTimedOut(bool aggregate)
    {
        var runner = CreateRunner();
        Exception failure = aggregate
            ? new AggregateException("Private error details")
            : new Win32Exception("Private error details");
        var process = Queue(new FakeProcess { KillFailure = failure });
        var invocation = Invocation();
        var call = runner.RunAsync(invocation);
        await Within(_starter.NextStartAsync());
        await Within(_clock.WaitForTimerAsync(Limits.ReadOnlyTimeout));
        _clock.Advance(Limits.ReadOnlyTimeout);

        Assert.Equal(AgentCliCompletion.TimedOut, (await Within(call)).Completion);
        Assert.Equal(1, process.KillCount);
        Assert.Contains(_logger.Entries, entry => entry.Level == LogLevel.Warning
            && entry.Message == $"Agent CLI call {invocation.OperationId} kill failed {failure.GetType().Name}"
            && entry.Error is null);
    }

    /// <summary>Verifies a failed kill preserves caller cancellation.</summary>
    [Fact]
    public async Task RunAsync_ReadOnlyKillThrowsOnCancellation_LogsAndPropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var runner = CreateRunner();
        var process = Queue(new FakeProcess { KillFailure = new Win32Exception("Private error details") });
        var invocation = Invocation();
        var call = runner.RunAsync(invocation, cancellation.Token);
        await Within(_starter.NextStartAsync());

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Within(call));
        AssertWarning($"Agent CLI call {invocation.OperationId} kill failed Win32Exception");
        await Within(process.Disposed);
    }

    /// <summary>Verifies an exit observation failure delivered to the caller is not logged again.</summary>
    [Fact]
    public async Task RunAsync_ReadOnlyWaitThrowsBeforeDeadline_PropagatesWithoutWarning()
    {
        var runner = CreateRunner();
        var failure = new InvalidOperationException("Private error details");
        var process = Queue(new FakeProcess { ExitWaitFailure = failure });
        var call = runner.RunAsync(Invocation());
        await Within(_starter.NextStartAsync());

        process.Exit();

        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => Within(call)));
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    /// <summary>Verifies disposal after the grace period when a failed kill leaves the child running.</summary>
    [Fact]
    public async Task RunAsync_ReadOnlyKillFailsAndChildKeepsRunning_DisposesAfterGrace()
    {
        var runner = CreateRunner();
        var process = Queue(new FakeProcess { KeepRunningOnKill = true, KillFailure = new Win32Exception() });
        var call = runner.RunAsync(Invocation());
        await ReachGraceAsync(process, Limits.ReadOnlyTimeout);

        Assert.Equal(0, process.DisposeCount);
        _clock.Advance(Limits.KillDrainGrace);

        Assert.Equal(AgentCliCompletion.TimedOut, (await Within(call)).Completion);
        await Within(process.Disposed);
        Assert.Equal(1, process.DisposeCount);
    }

    /// <summary>Verifies that grace expiry cancels the process exit wait after a failed kill.</summary>
    [Fact]
    public async Task RunAsync_ReadOnlyKillFailsAndGraceExpires_CancelsExitWait()
    {
        var runner = CreateRunner();
        var process = Queue(new FakeProcess { KeepRunningOnKill = true, KillFailure = new Win32Exception() });
        var call = runner.RunAsync(Invocation());
        await ReachGraceAsync(process, Limits.ReadOnlyTimeout);

        Assert.False(process.ExitWaitToken.IsCancellationRequested);
        _clock.Advance(Limits.KillDrainGrace);

        Assert.Equal(AgentCliCompletion.TimedOut, (await Within(call)).Completion);
        await Within(process.Disposed);
        Assert.True(process.ExitWaitToken.IsCancellationRequested);
    }

    /// <summary>Verifies the deadline logs when cleanup is still pending at the end of the grace period.</summary>
    [Fact]
    public async Task RunAsync_ReadOnlyCleanupOutlastsGrace_LogsPendingAndReturnsTimedOut()
    {
        var runner = CreateRunner();
        var releaseDisposal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var process = Queue(new FakeProcess { OnDispose = () => BlockUntil(releaseDisposal.Task) });
        var invocation = Invocation();
        var call = runner.RunAsync(invocation);
        try
        {
            await Within(_starter.NextStartAsync());
            await Within(_clock.WaitForTimerAsync(Limits.ReadOnlyTimeout));
            process.Exit();
            await Within(process.Disposed);
            _clock.Advance(Limits.ReadOnlyTimeout);
            await Within(_clock.WaitForTimerAsync(Limits.KillDrainGrace));
            _clock.Advance(Limits.KillDrainGrace);

            Assert.Equal(AgentCliCompletion.TimedOut, (await Within(call)).Completion);
            AssertWarning($"Agent CLI call {invocation.OperationId} {invocation.ExpectedCommand} cleanup is still pending");
        }
        finally
        {
            releaseDisposal.TrySetResult();
        }
    }

    /// <summary>Verifies a read-only cleanup fault is logged after caller cancellation has propagated.</summary>
    [Fact]
    public async Task RunAsync_ReadOnlyDisposalThrowsAfterCancellation_LogsFailure()
    {
        using var cancellation = new CancellationTokenSource();
        var runner = CreateRunner();
        var releaseDisposal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Queue(new FakeProcess
        {
            OnDispose = () =>
            {
                BlockUntil(releaseDisposal.Task);
                throw new InvalidOperationException("Private error details");
            }
        });
        var invocation = Invocation();
        var call = runner.RunAsync(invocation, cancellation.Token);
        try
        {
            await Within(_starter.NextStartAsync());
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Within(call));
        }
        finally
        {
            releaseDisposal.TrySetResult();
        }

        var message = $"Agent CLI call {invocation.OperationId} {invocation.ExpectedCommand} execution failed InvalidOperationException";
        await Within(_logger.WarningLogged.Task);
        AssertWarning(message);
    }

    /// <summary>Verifies cancellation can reach the kill boundary after process disposal.</summary>
    [Fact]
    public async Task RunAsync_ReadOnlyCancellationDuringDisposal_KillAfterDisposeIsHarmless()
    {
        using var cancellation = new CancellationTokenSource();
        var runner = CreateRunner();
        var process = Queue(new FakeProcess());
        process.OnDispose = () =>
        {
            cancellation.Cancel();
            BlockUntil(process.KillCalled);
        };

        var call = runner.RunAsync(Invocation(), cancellation.Token);
        await Within(_starter.NextStartAsync());
        process.Exit();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Within(call));
        Assert.True(process.KilledAfterDispose);
        Assert.Equal(1, process.KillCount);
        Assert.Equal(1, process.DisposeCount);
    }

    /// <summary>Publishes the observed exit code even if an output stream fails after exit.</summary>
    [Theory]
    [InlineData(0, false, false, 0)]
    [InlineData(4, false, false, 4)]
    [InlineData(0, true, false, 0)]
    [InlineData(0, false, true, null)]
    public async Task Runner_MutationEndsAfterNotice_ReportsExitCode(
        int exitCode, bool failPipe, bool failWait, int? expectedExitCode)
    {
        var runner = CreateRunner();
        var process = Queue(new FakeProcess
        {
            ExitCode = exitCode,
            OutputEndFailure = failPipe ? new IOException("Output failed.") : null,
            ExitWaitFailure = failWait ? new IOException("Exit wait failed.") : null
        });
        var invocation = Invocation(mutating: true);
        var completed = CompletionSignal();
        using var subscription = _registry.SubscribeCompleted(invocation.RunId!.Value, entry => completed.TrySetResult(entry));
        var pending = runner.RunAsync(invocation);
        await Within(_starter.NextStartAsync());
        await Within(_clock.WaitForTimerAsync(Limits.StillRunningNotice));
        _clock.Advance(Limits.StillRunningNotice);
        Assert.Equal(AgentCliCompletion.StillRunning, (await Within(pending)).Completion);
        Assert.Null(Assert.Single(_registry.Running(invocation.RunId.Value)).ExitCode);

        process.Exit();

        var ended = await Within(completed.Task);
        Assert.Equal(invocation.OperationId, ended.OperationId);
        Assert.Equal(expectedExitCode, ended.ExitCode);
    }

    /// <summary>Verifies a started mutation survives caller cancellation and reports its completion.</summary>
    [Fact]
    public async Task RunAsync_MutatingCallerCancelsAfterStart_ReturnsStillRunningWithoutKill()
    {
        using var cancellation = new CancellationTokenSource();
        var runner = CreateRunner();
        var process = Queue(new FakeProcess { ExitCode = 7 });
        var invocation = Invocation(mutating: true);
        var completed = CompletionSignal();
        using var subscription = _registry.SubscribeCompleted(invocation.RunId!.Value, entry => completed.TrySetResult(entry));
        var call = runner.RunAsync(invocation, cancellation.Token);
        await Within(_starter.NextStartAsync());
        cancellation.Cancel();
        await Within(_clock.WaitForTimerAsync(Limits.StillRunningNotice));

        Assert.False(call.IsCompleted);
        _clock.Advance(Limits.StillRunningNotice);
        Assert.Equal(AgentCliCompletion.StillRunning, (await Within(call)).Completion);
        Assert.Equal(0, process.KillCount);
        Assert.Equal(invocation.OperationId, Assert.Single(_registry.Running(invocation.RunId!.Value)).OperationId);
        process.Exit();
        Assert.Equal(invocation.OperationId, (await Within(completed.Task)).OperationId);
        Assert.Empty(_registry.Running(invocation.RunId!.Value));
        Assert.Contains(_logger.Entries, entry => entry.Level == LogLevel.Information
            && entry.Message.Contains(invocation.OperationId.ToString(), StringComparison.Ordinal)
            && entry.Message.Contains("finished with exit 7", StringComparison.Ordinal));
        Assert.Equal(0, process.KillCount);
    }

    /// <summary>Verifies an early exit reaches the caller and releases the reservation.</summary>
    [Fact]
    public async Task RunAsync_MutatingExitBeforeNotice_ReturnsExitedAndReleasesReservation()
    {
        var runner = CreateRunner();
        var process = Queue(new FakeProcess());
        var invocation = Invocation(mutating: true);
        var completed = CompletionSignal();
        using var subscription = _registry.SubscribeCompleted(invocation.RunId!.Value, entry => completed.TrySetResult(entry));
        var call = runner.RunAsync(invocation);
        await Within(_starter.NextStartAsync());
        process.Exit();

        Assert.Equal(AgentCliCompletion.Exited, (await Within(call)).Completion);
        Assert.Equal(invocation.OperationId, (await Within(completed.Task)).OperationId);
        Assert.Empty(_registry.Running(invocation.RunId!.Value));
        Assert.Equal(1, process.DisposeCount);
    }

    /// <summary>Verifies a blocked completion subscriber cannot replace an exit with a notice.</summary>
    [Fact]
    public async Task RunAsync_MutatingExitedSubscriberHeldPastNotice_ReturnsExited()
    {
        var runner = CreateRunner();
        var process = Queue(new FakeProcess());
        var invocation = Invocation(mutating: true);
        var entered = CompletionSignal();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var subscription = _registry.SubscribeCompleted(invocation.RunId!.Value, entry =>
        {
            entered.TrySetResult(entry);
            BlockUntil(release.Task);
        });
        try
        {
            var call = runner.RunAsync(invocation);
            await Within(_starter.NextStartAsync());
            await Within(_clock.WaitForTimerAsync(Limits.StillRunningNotice));
            process.Exit();
            await Within(entered.Task);

            _clock.Advance(Limits.StillRunningNotice + TimeSpan.FromTicks(1));
            Assert.Equal(AgentCliCompletion.Exited, (await Within(call)).Completion);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    /// <summary>Verifies an execution timeout exception is propagated as an execution failure.</summary>
    [Fact]
    public async Task RunAsync_MutatingExitObservationThrowsTimeout_PropagatesFailure()
    {
        var runner = CreateRunner();
        var failure = new TimeoutException("Exit observation failed.");
        var process = Queue(new FakeProcess { ExitWaitFailure = failure });
        var invocation = Invocation(mutating: true);
        var completed = CompletionSignal();
        using var subscription = _registry.SubscribeCompleted(invocation.RunId!.Value, entry => completed.TrySetResult(entry));
        var call = runner.RunAsync(invocation);
        await Within(_starter.NextStartAsync());
        await Within(_clock.WaitForTimerAsync(Limits.StillRunningNotice));
        process.Exit();

        Assert.Same(failure, await Assert.ThrowsAsync<TimeoutException>(() => Within(call)));
        await Within(completed.Task);
        Assert.Equal(0, process.KillCount);
        Assert.Equal(1, process.DisposeCount);
    }

    /// <summary>Verifies a wait failure is reported immediately while the reservation survives until EOF and disposal.</summary>
    [Fact]
    public async Task RunAsync_MutatingWaitFailsBeforeChildExits_KeepsReservationUntilDisposalReturns()
    {
        var runner = CreateRunner();
        var failure = new InvalidOperationException("Private error details");
        var process = Queue(new FakeProcess { FailWaitBeforeExit = true, ExitWaitFailure = failure });
        var invocation = Invocation(mutating: true);
        var disposing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDisposal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        process.OnDispose = () =>
        {
            disposing.TrySetResult();
            BlockUntil(releaseDisposal.Task);
        };
        var completed = CompletionSignal();
        using var subscription = _registry.SubscribeCompleted(invocation.RunId!.Value, entry => completed.TrySetResult(entry));
        try
        {
            var call = runner.RunAsync(invocation);
            Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => Within(call)));
            AssertWarning($"Agent CLI call {invocation.OperationId} {invocation.ExpectedCommand} execution failed InvalidOperationException");
            Assert.Equal(0, process.DisposeCount);
            Assert.Equal(invocation.OperationId, Assert.Single(_registry.Running(invocation.RunId.Value)).OperationId);
            Assert.Equal(AgentCliCompletion.AlreadyRunning, (await Within(runner.RunAsync(invocation))).Completion);

            process.Exit();
            await Within(disposing.Task);
            Assert.False(completed.Task.IsCompleted);
            Assert.Single(_registry.Running(invocation.RunId.Value));
        }
        finally
        {
            process.Exit();
            releaseDisposal.TrySetResult();
        }

        await Within(completed.Task);
        Assert.Empty(_registry.Running(invocation.RunId.Value));
        Assert.Equal(1, process.DisposeCount);
        Assert.Equal(0, process.KillCount);
    }

    /// <summary>Verifies a mutation failure is logged after the caller receives the running notice.</summary>
    [Fact]
    public async Task RunAsync_MutatingWaitFailsAfterStillRunning_LogsFailure()
    {
        var runner = CreateRunner();
        var process = Queue(new FakeProcess { ExitWaitFailure = new InvalidOperationException("Private error details") });
        var invocation = Invocation(mutating: true);
        var completed = CompletionSignal();
        using var subscription = _registry.SubscribeCompleted(invocation.RunId!.Value, entry => completed.TrySetResult(entry));
        var call = runner.RunAsync(invocation);
        await Within(_starter.NextStartAsync());
        await Within(_clock.WaitForTimerAsync(Limits.StillRunningNotice));

        _clock.Advance(Limits.StillRunningNotice);
        Assert.Equal(AgentCliCompletion.StillRunning, (await Within(call)).Completion);
        process.Exit();

        await Within(completed.Task);
        AssertWarning($"Agent CLI call {invocation.OperationId} {invocation.ExpectedCommand} execution failed InvalidOperationException");
    }

    /// <summary>Verifies a mutation disposal failure is logged after the result has been published.</summary>
    [Fact]
    public async Task RunAsync_MutatingDisposalThrowsAfterExit_LogsFailureAndReleasesReservation()
    {
        var runner = CreateRunner();
        var process = Queue(new FakeProcess { OnDispose = () => throw new InvalidOperationException("Private error details") });
        var invocation = Invocation(mutating: true);
        var completed = CompletionSignal();
        using var subscription = _registry.SubscribeCompleted(invocation.RunId!.Value, entry => completed.TrySetResult(entry));
        var call = runner.RunAsync(invocation);
        await Within(_starter.NextStartAsync());

        process.Exit();

        Assert.Equal(AgentCliCompletion.Exited, (await Within(call)).Completion);
        await Within(completed.Task);
        Assert.Empty(_registry.Running(invocation.RunId.Value));
        AssertWarning($"Agent CLI call {invocation.OperationId} {invocation.ExpectedCommand} execution failed InvalidOperationException");
    }

    /// <summary>Verifies an early stdin fault keeps the mutation reserved until exit.</summary>
    [Fact]
    public async Task RunAsync_MutatingChildClosesStdinAndKeepsRunning_KeepsReservationUntilExit()
    {
        var runner = CreateRunner();
        var process = Queue(new FakeProcess { CloseStdinEarly = true });
        var invocation = Invocation(mutating: true) with { Stdin = [4] };
        var completed = CompletionSignal();
        var completedCount = 0;
        using var subscription = _registry.SubscribeCompleted(invocation.RunId!.Value, entry =>
        {
            Interlocked.Increment(ref completedCount);
            completed.TrySetResult(entry);
        });
        var call = runner.RunAsync(invocation);
        await Within(_starter.NextStartAsync());
        await Within(process.StdinWriteEnded);

        var duplicate = await Within(runner.RunAsync(invocation with { OperationId = Guid.NewGuid() }));
        Assert.Equal(AgentCliCompletion.AlreadyRunning, duplicate.Completion);
        Assert.Equal(invocation.OperationId, duplicate.RunningOperationId);
        Assert.Equal(invocation.OperationId, Assert.Single(_registry.Running(invocation.RunId!.Value)).OperationId);
        Assert.False(completed.Task.IsCompleted);
        Assert.False(call.IsCompleted);

        process.Exit();
        Assert.Equal(AgentCliCompletion.Exited, (await Within(call)).Completion);
        await Within(completed.Task);
        Assert.Equal(1, Volatile.Read(ref completedCount));
        Assert.Single(_starter.Calls);
        Assert.Contains(_logger.Entries, entry => entry.Level == LogLevel.Warning
            && entry.Message == $"Agent CLI call {invocation.OperationId} {invocation.ExpectedCommand} stdin pipe fault IOException"
            && entry.Error is null);
    }

    /// <summary>Verifies cleanup and the caller outcome after the notice has fired.</summary>
    [Fact]
    public async Task RunAsync_MutatingExitsAfterStillRunning_DisposesProcessOnce()
    {
        var runner = CreateRunner();
        var process = Queue(new FakeProcess());
        var invocation = Invocation(mutating: true);
        var completed = CompletionSignal();
        using var subscription = _registry.SubscribeCompleted(invocation.RunId!.Value, entry => completed.TrySetResult(entry));
        var call = runner.RunAsync(invocation);
        await Within(_starter.NextStartAsync());
        await Within(_clock.WaitForTimerAsync(Limits.StillRunningNotice));
        _clock.Advance(Limits.StillRunningNotice);

        Assert.Single(_registry.Running(invocation.RunId!.Value));
        Assert.Equal(0, process.DisposeCount);
        process.Exit();
        await Within(completed.Task);
        Assert.Equal(AgentCliCompletion.StillRunning, (await Within(call)).Completion);
        Assert.Equal(0, process.KillCount);
        Assert.Equal(1, process.DisposeCount);
        Assert.True(process.OutputRead.IsCompletedSuccessfully);
        Assert.Empty(_registry.Running(invocation.RunId!.Value));
    }

    /// <summary>Verifies a matching mutation reports the already running operation.</summary>
    [Fact]
    public async Task RunAsync_MatchingMutationAlreadyRunning_ReturnsFirstOperationId()
    {
        var runner = CreateRunner();
        var process = Queue(new FakeProcess());
        var invocation = Invocation(mutating: true);
        var first = runner.RunAsync(invocation);
        await Within(_starter.NextStartAsync());

        var duplicate = await Within(runner.RunAsync(invocation with { OperationId = Guid.NewGuid() }));
        Assert.Equal(AgentCliCompletion.AlreadyRunning, duplicate.Completion);
        Assert.Equal(invocation.OperationId, duplicate.RunningOperationId);
        Assert.Single(_starter.Calls);

        process.Exit();
        Assert.Equal(AgentCliCompletion.Exited, (await Within(first)).Completion);
    }

    /// <summary>Verifies an operation ID can be reused after its reservation is released.</summary>
    [Fact]
    public async Task SameOperationIdTwice_StartsCliTwice()
    {
        var runner = CreateRunner();
        var invocation = Invocation(mutating: true);
        for (var index = 0; index < 2; index++)
        {
            var completed = CompletionSignal();
            using var subscription = _registry.SubscribeCompleted(invocation.RunId!.Value, entry => completed.TrySetResult(entry));
            var process = Queue(new FakeProcess());
            var call = runner.RunAsync(invocation);
            await Within(_starter.NextStartAsync());
            process.Exit();
            Assert.Equal(AgentCliCompletion.Exited, (await Within(call)).Completion);
            Assert.Equal(invocation.OperationId, (await Within(completed.Task)).OperationId);
        }

        Assert.Equal(2, _starter.Calls.Count);
    }

    /// <summary>Verifies output is drained before the child needs to read stdin.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_ChildWritesStdoutBeforeReadingStdin_CompletesWithoutDeadlock(bool mutating)
    {
        var runner = CreateRunner();
        byte[] stdout = [1, 2, 3];
        byte[] stdin = [4, 5];
        var process = Queue(new FakeProcess(stdout) { WaitForStdoutBeforeWritingStdin = true });
        var call = runner.RunAsync(Invocation(mutating) with { Stdin = stdin });

        await Within(process.StdinClosed);
        process.Exit();
        var result = await Within(call);
        Assert.Equal(AgentCliCompletion.Exited, result.Completion);
        Assert.Equal(stdin, process.StdinBytes);
        Assert.Equal(stdout, result.Stdout);
        Assert.False(result.StdoutTruncated);
    }

    /// <summary>Verifies a start failure is reported and releases the reservation.</summary>
    [Fact]
    public async Task RunAsync_StarterThrowsWin32Exception_ReturnsFailedToStartAndReleasesReservation()
    {
        var runner = CreateRunner();
        _starter.StartFailure = new Win32Exception(5, "Private error details");
        var invocation = Invocation(mutating: true);
        var result = await Within(runner.RunAsync(invocation));

        Assert.Equal(AgentCliCompletion.FailedToStart, result.Completion);
        Assert.False(string.IsNullOrWhiteSpace(result.StartProblem));
        AssertWarning($"Agent CLI call {invocation.OperationId} {invocation.ExpectedCommand} start failed Win32Exception (native error 5)");
        Assert.Single(_starter.Calls);
        Assert.Empty(_registry.Running(invocation.RunId!.Value));
    }

    /// <summary>Verifies the invalid-operation start failure is logged and releases the reservation.</summary>
    [Fact]
    public async Task RunAsync_StarterThrowsInvalidOperationException_ReturnsFailedToStartAndReleasesReservation()
    {
        var runner = CreateRunner();
        _starter.StartFailure = new InvalidOperationException("Private error details");
        var invocation = Invocation(mutating: true);

        var result = await Within(runner.RunAsync(invocation));

        Assert.Equal(AgentCliCompletion.FailedToStart, result.Completion);
        Assert.False(string.IsNullOrWhiteSpace(result.StartProblem));
        AssertWarning($"Agent CLI call {invocation.OperationId} {invocation.ExpectedCommand} start failed InvalidOperationException");
        Assert.Empty(_registry.Running(invocation.RunId!.Value));
    }

    /// <summary>Verifies a detached nonzero exit writes exactly one sanitized warning.</summary>
    [Fact]
    public async Task Runner_DetachedMutationExitsNonZero_LogsOneScrubbedWarning()
    {
        var invocation = Invocation(mutating: true) with
        {
            Arguments = ["observe", _directory.FullName, "api_key=arg-secret"]
        };
        var stdout = $$"""{"schemaVersion":1,"command":"observe","runId":"{{invocation.RunId}}","ok":false,"error":{"code":"StateMissing"} }""";

        await ExitMutationAsync(invocation, exitCode: 6, detached: true, stdout: stdout,
            stderr: @"at C:\private-stderr api_key=stderr-secret");

        AssertWarning($"Agent CLI call {invocation.OperationId} observe failed: completion Exited, exit 6, code StateMissing, arguments observe <run root> api_key=<redacted>, stderr at <path>");
    }

    /// <summary>Verifies the caller owns the warning when it observes a nonzero exit.</summary>
    [Fact]
    public async Task Runner_ObservedMutationExitsNonZero_WritesNoRunnerWarning()
    {
        await ExitMutationAsync(Invocation(mutating: true), exitCode: 6, detached: false);

        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    /// <summary>Verifies a detached successful exit writes no warning.</summary>
    [Fact]
    public async Task Runner_DetachedMutationExitsZero_WritesNoWarning()
    {
        await ExitMutationAsync(Invocation(mutating: true), exitCode: 0, detached: true);

        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    /// <summary>Verifies separate callers share one process slot until the decision process exits.</summary>
    [Fact]
    public async Task RunAsync_RejectWhileApplyOfSameRunIsRunning_StartsOneProcess()
    {
        var firstRunner = CreateRunner();
        var secondRunner = CreateRunner();
        var runId = Guid.NewGuid();
        var apply = AgentCliCommands.Apply(runId, PreviewId, PreviewHash, Guid.NewGuid());
        var reject = AgentCliCommands.Reject(runId, PreviewId, PreviewHash, "Owner reason", Guid.NewGuid());
        var applyProcess = Queue(new FakeProcess());
        var applyCompleted = CompletionSignal();
        using var subscription = _registry.SubscribeCompleted(runId, entry => applyCompleted.TrySetResult(entry));

        var applyCall = firstRunner.RunAsync(apply);
        Assert.Same(applyProcess, await Within(_starter.NextStartAsync()));
        var beforeNotice = await Within(secondRunner.RunAsync(reject));
        Assert.Equal(AgentCliCompletion.AlreadyRunning, beforeNotice.Completion);
        Assert.Equal(apply.OperationId, beforeNotice.RunningOperationId);
        Assert.Single(_starter.Calls);

        await Within(_clock.WaitForTimerAsync(Limits.StillRunningNotice));
        _clock.Advance(Limits.StillRunningNotice);
        Assert.Equal(AgentCliCompletion.StillRunning, (await Within(applyCall)).Completion);
        var afterNotice = await Within(secondRunner.RunAsync(reject));
        Assert.Equal(AgentCliCompletion.AlreadyRunning, afterNotice.Completion);
        Assert.Equal(apply.OperationId, afterNotice.RunningOperationId);
        Assert.Single(_starter.Calls);

        applyProcess.Exit();
        Assert.Equal("apply", (await Within(applyCompleted.Task)).Command);

        var rejectProcess = Queue(new FakeProcess());
        var rejectCall = secondRunner.RunAsync(reject);
        Assert.Same(rejectProcess, await Within(_starter.NextStartAsync()));
        rejectProcess.Exit();
        Assert.Equal(AgentCliCompletion.Exited, (await Within(rejectCall)).Completion);
    }

    /// <summary>Verifies a decision wait failure keeps the shared slot until the child exits.</summary>
    [Fact]
    public async Task RunAsync_DecisionWaitFailsBeforeExit_KeepsSharedSlotUntilExit()
    {
        var runner = CreateRunner();
        var runId = Guid.NewGuid();
        var reject = AgentCliCommands.Reject(runId, PreviewId, PreviewHash, "Owner reason", Guid.NewGuid());
        var apply = AgentCliCommands.Apply(runId, PreviewId, PreviewHash, Guid.NewGuid());
        var exception = new InvalidOperationException("Process wait failed");
        var process = Queue(new FakeProcess { FailWaitBeforeExit = true, ExitWaitFailure = exception });
        var completed = CompletionSignal();
        using var subscription = _registry.SubscribeCompleted(runId, entry => completed.TrySetResult(entry));

        try
        {
            var call = runner.RunAsync(reject);
            Assert.Same(exception, await Assert.ThrowsAsync<InvalidOperationException>(() => Within(call)));
            Assert.Equal(AgentCliCompletion.AlreadyRunning, (await Within(runner.RunAsync(apply))).Completion);
        }
        finally
        {
            process.Exit();
        }

        Assert.Equal("reject", (await Within(completed.Task)).Command);

        using var reservation = _registry.TryBegin(new AgentCliInFlightCall(
            apply.OperationId, runId, "apply", _clock.GetUtcNow()), out _);
        Assert.NotNull(reservation);
    }

    /// <summary>Verifies caller cancellation keeps the shared slot until the decision process exits.</summary>
    [Fact]
    public async Task RunAsync_DecisionCallerCancels_ReleasesSharedSlotAfterExit()
    {
        using var cancellation = new CancellationTokenSource();
        var runner = CreateRunner();
        var runId = Guid.NewGuid();
        var apply = AgentCliCommands.Apply(runId, PreviewId, PreviewHash, Guid.NewGuid());
        var reject = AgentCliCommands.Reject(runId, PreviewId, PreviewHash, "Owner reason", Guid.NewGuid());
        var process = Queue(new FakeProcess());
        var completed = CompletionSignal();
        using var subscription = _registry.SubscribeCompleted(runId, entry => completed.TrySetResult(entry));

        var call = runner.RunAsync(reject, cancellation.Token);
        await Within(_starter.NextStartAsync());
        cancellation.Cancel();
        await Within(_clock.WaitForTimerAsync(Limits.StillRunningNotice));
        _clock.Advance(Limits.StillRunningNotice);

        Assert.Equal(AgentCliCompletion.StillRunning, (await Within(call)).Completion);
        Assert.Equal(AgentCliCompletion.AlreadyRunning, (await Within(runner.RunAsync(apply))).Completion);
        Assert.Equal(0, process.KillCount);
        process.Exit();
        Assert.Equal("reject", (await Within(completed.Task)).Command);

        using var reservation = _registry.TryBegin(new AgentCliInFlightCall(
            apply.OperationId, runId, "apply", _clock.GetUtcNow()), out _);
        Assert.NotNull(reservation);
    }

    /// <summary>Verifies a detached rejection redacts both copies of the owner reason.</summary>
    [Fact]
    public async Task Runner_DetachedRejectExitsNonZero_LogsNoReasonText()
    {
        const string reason = "Préserver \"glass harbor\"\nSecond distinctive line";
        var invocation = AgentCliCommands.Reject(Guid.NewGuid(), PreviewId, PreviewHash, reason, Guid.NewGuid());
        var stdout = $$"""{"schemaVersion":1,"command":"reject","runId":"{{invocation.RunId}}","ok":false,"error":{"code":"StaleRevision"} }""";

        await Within(ExitMutationAsync(invocation, exitCode: 4, detached: true, stdout: stdout, stderr: $"Rejected: {reason}"));

        AssertWarning($"Agent CLI call {invocation.OperationId} reject failed: completion Exited, exit 4, code StaleRevision, arguments agent reject {invocation.RunId} {PreviewId} --expected-preview-hash {PreviewHash} -- <redacted>, stderr <redacted>");
    }

    /// <summary>Verifies a detached rejection omits unknown error codes that may contain owner text.</summary>
    [Fact]
    public async Task Runner_DetachedRejectRepeatsReasonAsErrorCode_LogsNone()
    {
        const string reason = "GlassHarbor";
        var invocation = AgentCliCommands.Reject(Guid.NewGuid(), PreviewId, PreviewHash, reason, Guid.NewGuid());
        var stdout = $$"""{"schemaVersion":1,"command":"reject","runId":"{{invocation.RunId}}","ok":false,"error":{"code":"{{reason}}"} }""";

        await Within(ExitMutationAsync(invocation, exitCode: 4, detached: true, stdout: stdout));

        AssertWarning($"Agent CLI call {invocation.OperationId} reject failed: completion Exited, exit 4, code none, arguments agent reject {invocation.RunId} {PreviewId} --expected-preview-hash {PreviewHash} -- <redacted>, stderr <redacted>");
    }

    private async Task ExitMutationAsync(
        AgentCliInvocation invocation, int exitCode, bool detached, string stdout = "", string stderr = "")
    {
        var runner = CreateRunner();
        var process = Queue(new FakeProcess(Encoding.UTF8.GetBytes(stdout), Encoding.UTF8.GetBytes(stderr))
        {
            ExitCode = exitCode
        });
        var completed = CompletionSignal();
        using var subscription = _registry.SubscribeCompleted(invocation.RunId!.Value, entry => completed.TrySetResult(entry));
        var call = runner.RunAsync(invocation);
        await Within(_starter.NextStartAsync());
        if (detached)
        {
            await Within(_clock.WaitForTimerAsync(Limits.StillRunningNotice));
            _clock.Advance(Limits.StillRunningNotice);
            Assert.Equal(AgentCliCompletion.StillRunning, (await Within(call)).Completion);
        }

        process.Exit();
        if (!detached)
        {
            var result = await Within(call);
            Assert.Equal(AgentCliCompletion.Exited, result.Completion);
            Assert.Equal(exitCode, result.ExitCode);
        }

        await Within(completed.Task);
    }

    private void AssertWarning(string message)
    {
        var entry = Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Equal(message, entry.Message);
        Assert.Null(entry.Error);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _options.Dispose();
        _directory.Delete(recursive: true);
    }

    private async Task ReachGraceAsync(FakeProcess process, TimeSpan deadline)
    {
        await Within(_starter.NextStartAsync());
        await Within(_clock.WaitForTimerAsync(deadline));
        _clock.Advance(deadline);
        await Within(process.KillCalled);
        await Within(_clock.WaitForTimerAsync(Limits.KillDrainGrace, count: 2));
    }

    private AgentCliRunner CreateRunner(bool cliExists = true, bool useDefaultRoot = true, string? root = null)
    {
        if (cliExists)
        {
            File.WriteAllBytes(Path.Combine(_directory.FullName, AgentCliLocator.DefaultFileName), []);
        }

        var host = new FakeAgentHostEnvironment { ProcessDirectory = _directory.FullName };
        if (useDefaultRoot)
        {
            host.Variables[IAgentHostEnvironment.RunRootVariable] = _directory.FullName;
        }
        else if (root is not null)
        {
            host.Variables[IAgentHostEnvironment.RunRootVariable] = root;
        }

        var locator = new AgentCliLocator(_options.GetRequiredService<IOptionsMonitor<AgentWorkbenchOptions>>(), host);
        return new AgentCliRunner(locator, host, _starter, _registry, Limits, _clock, _logger);
    }

    private FakeProcess Queue(FakeProcess process)
    {
        _starter.Processes.Enqueue(process);
        return process;
    }

    private static AgentCliInvocation Invocation(bool mutating = false)
    {
        var command = mutating ? "observe" : "status";
        return new AgentCliInvocation([command], mutating ? AgentCliCallKind.Mutating : AgentCliCallKind.ReadOnly,
            AgentCliEnvelopeFamily.Agent, command, Guid.NewGuid(), Guid.NewGuid(), null, null);
    }

    private static TaskCompletionSource<AgentCliInFlightCall> CompletionSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static void BlockUntil(Task signal) => signal.WaitAsync(HangLimit).GetAwaiter().GetResult();

    private static Task Within(Task task) => task.WaitAsync(HangLimit);

    private static Task<T> Within<T>(Task<T> task) => task.WaitAsync(HangLimit);

    private sealed class RecordingLogger : ILogger<AgentCliRunner>
    {
        public ConcurrentQueue<(LogLevel Level, string Message, Exception? Error)> Entries { get; } = new();

        public TaskCompletionSource WarningLogged { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Enqueue((logLevel, formatter(state, exception), exception));
            if (logLevel == LogLevel.Warning)
            {
                WarningLogged.TrySetResult();
            }
        }
    }
}
