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
    [Fact]
    public async Task RunAsync_ReadOnlyKillThrowsAtDeadline_LogsAndReturnsTimedOut()
    {
        var runner = CreateRunner();
        var process = Queue(new FakeProcess { KillFailure = new Win32Exception("Private error details") });
        var invocation = Invocation();
        var call = runner.RunAsync(invocation);
        await Within(_starter.NextStartAsync());
        await Within(_clock.WaitForTimerAsync(Limits.ReadOnlyTimeout));
        _clock.Advance(Limits.ReadOnlyTimeout);

        Assert.Equal(AgentCliCompletion.TimedOut, (await Within(call)).Completion);
        Assert.Equal(1, process.KillCount);
        Assert.Contains(_logger.Entries, entry => entry.Level == LogLevel.Warning
            && entry.Message == $"Agent CLI call {invocation.OperationId} kill failed Win32Exception"
            && entry.Error is null);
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
        _starter.StartFailure = new Win32Exception();
        var invocation = Invocation(mutating: true);
        var result = await Within(runner.RunAsync(invocation));

        Assert.Equal(AgentCliCompletion.FailedToStart, result.Completion);
        Assert.False(string.IsNullOrWhiteSpace(result.StartProblem));
        Assert.Single(_starter.Calls);
        Assert.Empty(_registry.Running(invocation.RunId!.Value));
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

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Enqueue((logLevel, formatter(state, exception), exception));
    }
}
