using System.Diagnostics;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Tests the system CLI process lifecycle.</summary>
public sealed class SystemAgentCliProcessStarterTests
{
    /// <summary>Verifies killing a child that has already exited is harmless.</summary>
    [Fact]
    public async Task KillTree_ProcessHasExited_DoesNotThrow()
    {
        using var process = StartChild();
        using var hangLimit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await process.WaitForExitAsync(hangLimit.Token);

        process.KillTree();
    }

    /// <summary>Verifies killing a disposed child is harmless.</summary>
    [Fact]
    public async Task KillTree_ProcessIsDisposed_DoesNotThrow()
    {
        var process = StartChild();
        using (process)
        {
            using var hangLimit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await process.WaitForExitAsync(hangLimit.Token);
        }

        process.KillTree();
    }

    private static IAgentCliProcess StartChild()
    {
        var windows = OperatingSystem.IsWindows();
        var startInfo = new ProcessStartInfo(windows ? "cmd.exe" : "/bin/sh")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add(windows ? "/c" : "-c");
        startInfo.ArgumentList.Add("exit 0");
        return new SystemAgentCliProcessStarter().Start(startInfo);
    }
}
