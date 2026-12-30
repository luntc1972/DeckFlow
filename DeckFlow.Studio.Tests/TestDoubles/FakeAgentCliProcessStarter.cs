using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests;

/// <summary>Starts scripted processes and signals each successful start.</summary>
internal sealed class FakeAgentCliProcessStarter : IAgentCliProcessStarter
{
    private readonly Channel<FakeProcess> _starts = Channel.CreateUnbounded<FakeProcess>();

    /// <summary>Gets the queue of scripted processes.</summary>
    public ConcurrentQueue<FakeProcess> Processes { get; } = new();

    /// <summary>Gets the recorded start information.</summary>
    public ConcurrentQueue<ProcessStartInfo> Calls { get; } = new();

    /// <summary>Gets or sets the exception to throw at start.</summary>
    public Exception? StartFailure { get; set; }

    /// <inheritdoc />
    public IAgentCliProcess Start(ProcessStartInfo startInfo)
    {
        Calls.Enqueue(startInfo);
        if (StartFailure is { } failure)
        {
            throw failure;
        }

        if (!Processes.TryDequeue(out var process))
        {
            throw new InvalidOperationException("No process was scripted for this start.");
        }

        _starts.Writer.TryWrite(process);
        return process;
    }

    /// <summary>Waits for the next successful start.</summary>
    public Task<FakeProcess> NextStartAsync() => _starts.Reader.ReadAsync().AsTask();

    /// <summary>A scripted child with independently controlled exit and pipe lifetimes.</summary>
    internal sealed class FakeProcess(byte[]? stdout = null, byte[]? stderr = null) : IAgentCliProcess
    {
        private readonly OutputPipe _stdout = new(stdout ?? []);
        private readonly OutputPipe _stderr = new(stderr ?? []);
        private readonly InputPipe _stdin = new();
        private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _stdinWriteEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _killCalled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _killCount;
        private int _disposeCount;

        /// <summary>Gets or sets whether killing the child leaves its output pipes open.</summary>
        public bool KeepStreamsOpenOnKill { get; init; }

        /// <summary>Gets or sets whether a kill attempt leaves the child running.</summary>
        public bool KeepRunningOnKill { get; init; }

        /// <summary>Gets or sets whether stdin waits for stdout to reach EOF.</summary>
        public bool WaitForStdoutBeforeWritingStdin { get; init; }

        /// <summary>Gets or sets whether writing stdin waits for process disposal.</summary>
        public bool KeepStdinPendingUntilDispose { get; init; }

        /// <summary>Gets or sets whether the child rejects writes to stdin.</summary>
        public bool CloseStdinEarly { get; init; }

        /// <summary>Gets or sets a failure to throw after simulating termination.</summary>
        public Exception? KillFailure { get; init; }

        /// <summary>Gets a failure to throw instead of stdout EOF.</summary>
        public Exception? OutputEndFailure { get; init; }

        /// <summary>Gets or sets a failure to throw when observing process exit.</summary>
        public Exception? ExitWaitFailure { get; init; }

        /// <summary>Gets or sets whether exit observation fails before the child exits.</summary>
        public bool FailWaitBeforeExit { get; init; }

        /// <summary>Gets or sets a callback invoked at the end of disposal.</summary>
        public Action? OnDispose { get; set; }

        /// <summary>Gets the number of kill attempts.</summary>
        public int KillCount => Volatile.Read(ref _killCount);

        /// <summary>Gets the number of dispose calls.</summary>
        public int DisposeCount => Volatile.Read(ref _disposeCount);

        /// <summary>Gets whether a kill was attempted on the disposed process.</summary>
        public bool KilledAfterDispose { get; private set; }

        /// <summary>Gets a signal for a kill attempt.</summary>
        public Task KillCalled => _killCalled.Task;

        /// <summary>Gets a signal for process disposal and closure of its pipes.</summary>
        public Task Disposed => _disposed.Task;

        /// <summary>Gets a signal for completion of an attempted stdin write.</summary>
        public Task StdinWriteEnded => _stdinWriteEnded.Task;

        /// <summary>Gets a signal for closure of stdin.</summary>
        public Task StdinClosed => _stdin.Closed.Task;

        /// <summary>Gets signals for observed EOF on both output streams.</summary>
        public Task OutputRead => Task.WhenAll(_stdout.ReadToEnd.Task, _stderr.ReadToEnd.Task);

        /// <summary>Gets the stdin bytes written by the runner.</summary>
        public byte[] StdinBytes => _stdin.ToArray();

        /// <inheritdoc />
        public Stream StandardInput
        {
            get
            {
                _stdin.WriteBytes = WriteAsync;
                return _stdin;
            }
        }

        /// <inheritdoc />
        public Stream StandardOutput
        {
            get
            {
                if (WaitForStdoutBeforeWritingStdin)
                {
                    _stdout.End.TrySetResult();
                }

                _stdout.EndFailure = OutputEndFailure;
                return _stdout;
            }
        }

        /// <inheritdoc />
        public Stream StandardError => _stderr;

        /// <inheritdoc />
        public int ExitCode { get; init; }

        /// <summary>Gets the cancellation token supplied to the process exit wait.</summary>
        public CancellationToken ExitWaitToken { get; private set; }

        /// <summary>Allows the process to exit and its output pipes to reach EOF.</summary>
        public void Exit()
        {
            CloseOutput();
            _exited.TrySetResult();
        }

        /// <inheritdoc />
        public async Task WaitForExitAsync(CancellationToken cancellationToken)
        {
            ExitWaitToken = cancellationToken;
            if (!FailWaitBeforeExit)
            {
                await _exited.Task.WaitAsync(cancellationToken);
            }

            if (ExitWaitFailure is { } failure)
            {
                throw failure;
            }
        }

        /// <inheritdoc />
        public void KillTree()
        {
            Interlocked.Increment(ref _killCount);
            KilledAfterDispose = _disposed.Task.IsCompleted;
            if (!KilledAfterDispose && !KeepRunningOnKill)
            {
                if (!KeepStreamsOpenOnKill)
                {
                    CloseOutput();
                }

                _exited.TrySetResult();
            }

            _killCalled.TrySetResult();
            if (KillFailure is { } failure)
            {
                throw failure;
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            Interlocked.Increment(ref _disposeCount);
            CloseOutput();
            _stdin.Dispose();
            _disposed.TrySetResult();
            OnDispose?.Invoke();
        }

        private void CloseOutput()
        {
            _stdout.End.TrySetResult();
            _stderr.End.TrySetResult();
        }

        private async ValueTask WriteAsync(ReadOnlyMemory<byte> bytes)
        {
            try
            {
                if (CloseStdinEarly)
                {
                    throw new IOException("The child closed stdin.");
                }

                if (WaitForStdoutBeforeWritingStdin)
                {
                    await _stdout.ReadToEnd.Task;
                }

                if (KeepStdinPendingUntilDispose)
                {
                    await Disposed;
                    throw new ObjectDisposedException(nameof(FakeProcess));
                }

                _stdin.Write(bytes.Span);
            }
            finally
            {
                _stdinWriteEnded.TrySetResult();
            }
        }

        private sealed class OutputPipe(byte[] bytes) : MemoryStream(bytes)
        {
            public TaskCompletionSource End { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public Exception? EndFailure { get; set; }

            public TaskCompletionSource ReadToEnd { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                var count = await base.ReadAsync(buffer, cancellationToken);
                if (count == 0)
                {
                    await End.Task.WaitAsync(cancellationToken);
                    if (EndFailure is { } failure)
                    {
                        throw failure;
                    }

                    ReadToEnd.TrySetResult();
                }

                return count;
            }
        }

        private sealed class InputPipe : MemoryStream
        {
            public Func<ReadOnlyMemory<byte>, ValueTask>? WriteBytes { get; set; }

            public TaskCompletionSource Closed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
                WriteBytes!(buffer);

            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);
                Closed.TrySetResult();
            }
        }
    }
}
