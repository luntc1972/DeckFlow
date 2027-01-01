using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using DeckFlow.Studio.Services;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests.Services;

/// <summary>Verifies Windows error dialog suppression and its platform guard.</summary>
[Collection("ProcessErrorModeSerial")]
public sealed class WindowsErrorDialogsTests
{
    private const uint SemFailCriticalErrors = 0x0001;
    private const uint SemNoOpenFileErrorBox = 0x8000;

    /// <summary>Verifies suppression preserves the existing flags and is idempotent.</summary>
    [Fact]
    public void Suppress_WindowsWithExistingFlags_AddsCriticalErrorFlagIdempotently()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var originalMode = GetErrorMode();
        var initialMode = (originalMode | SemNoOpenFileErrorBox) & ~SemFailCriticalErrors;
        try
        {
            SetErrorMode(initialMode);

            WindowsErrorDialogs.Suppress();
            Assert.Equal(initialMode | SemFailCriticalErrors, GetErrorMode());

            WindowsErrorDialogs.Suppress();
            Assert.Equal(initialMode | SemFailCriticalErrors, GetErrorMode());
        }
        finally
        {
            SetErrorMode(originalMode);
        }
    }

    /// <summary>Verifies suppression can be called on non-Windows platforms.</summary>
    [Fact]
    public void Suppress_NonWindows_DoesNotThrow()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        WindowsErrorDialogs.Suppress();
    }

    /// <summary>Verifies an invalid executable fails to start without blocking the caller.</summary>
    /// <remarks><see cref="Suppress_WindowsWithExistingFlags_AddsCriticalErrorFlagIdempotently"/> verifies the flag itself.</remarks>
    [Fact]
    public async Task Suppress_InvalidExecutable_StartFailsWithoutBlocking()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var originalMode = GetErrorMode();
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            WindowsErrorDialogs.Suppress();

            var path = Path.Combine(directory.FullName, "invalid.exe");
            File.WriteAllText(path, "This file is not an executable.");
            var startInfo = new ProcessStartInfo(path)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };

            await Assert.ThrowsAsync<Win32Exception>(() => Task.Run(() =>
            {
                using var process = new SystemAgentCliProcessStarter().Start(startInfo);
            }).WaitAsync(TimeSpan.FromSeconds(15)));
        }
        finally
        {
            SetErrorMode(originalMode);
            directory.Delete(recursive: true);
        }
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetErrorMode();

    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);
}
