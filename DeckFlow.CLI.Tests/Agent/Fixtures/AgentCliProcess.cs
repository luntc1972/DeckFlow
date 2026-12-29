using System.Diagnostics;
using System.Text;
using DeckFlow.CLI.Tests;
using Xunit;

namespace DeckFlow.Core.Tests.Agent.Fixtures;

/// <summary>Starts the built CLI directly and captures its output.</summary>
internal static class AgentCliProcess
{
    internal static ProcessStartInfo CreateCliStartInfo(params string[] arguments)
    {
        var configuration = new FileInfo(typeof(AgentCliProcess).Assembly.Location).Directory!.Parent!.Name;
        var cliPath = Path.Combine(AgentStdinEncodingTests.GetRepoRoot(), "DeckFlow.CLI", "bin", configuration,
            "net10.0", "DeckFlow.CLI.dll");
        Assert.True(File.Exists(cliPath), $"The CLI build is missing: {cliPath}");

        var startInfo = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
            ArgumentList = { cliPath },
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    internal static async Task<(int ExitCode, string Stdout, string Stderr)> RunCliAsync(ProcessStartInfo startInfo, byte[]? wireBytes)
    {
        using var process = Process.Start(startInfo);
        Assert.NotNull(process);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            if (wireBytes is not null)
            {
                await process.StandardInput.BaseStream.WriteAsync(wireBytes, timeout.Token);
            }

            process.StandardInput.Close();
            await Task.WhenAll(process.WaitForExitAsync(timeout.Token), stdout, stderr);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            throw new TimeoutException("The CLI child process did not finish within 60 seconds.");
        }

        return (process.ExitCode, await stdout, await stderr);
    }
}
