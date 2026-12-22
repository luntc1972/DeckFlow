using System.Diagnostics;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Starts CLI processes using the system process API.</summary>
internal sealed class SystemAgentCliProcessStarter : IAgentCliProcessStarter
{
    /// <inheritdoc />
    public IAgentCliProcess Start(ProcessStartInfo startInfo)
    {
        var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"'{startInfo.FileName}' process failed to start.");
        return new SystemAgentCliProcess(process);
    }

    private sealed class SystemAgentCliProcess(Process process) : IAgentCliProcess
    {
        /// <inheritdoc />
        public Stream StandardInput => process.StandardInput.BaseStream;

        /// <inheritdoc />
        public Stream StandardOutput => process.StandardOutput.BaseStream;

        /// <inheritdoc />
        public Stream StandardError => process.StandardError.BaseStream;

        /// <inheritdoc />
        public int ExitCode => process.ExitCode;

        /// <inheritdoc />
        public Task WaitForExitAsync(CancellationToken cancellationToken) =>
            process.WaitForExitAsync(cancellationToken);

        /// <inheritdoc />
        public void KillTree()
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            using var processHandle = process;
            using var input = StandardInput;
            using var output = StandardOutput;
            using var error = StandardError;
        }
    }
}
