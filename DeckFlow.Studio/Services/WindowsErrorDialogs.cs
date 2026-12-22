using System.Runtime.InteropServices;

namespace DeckFlow.Studio.Services;

/// <summary>Suppresses Windows critical-error dialogs for Studio and its child processes.</summary>
internal static class WindowsErrorDialogs
{
    private const uint SemFailCriticalErrors = 0x0001;

    /// <summary>Adds the critical-error flag to the current process error mode on Windows.</summary>
    internal static void Suppress()
    {
        if (OperatingSystem.IsWindows())
        {
            // Set the process-wide mode at startup. Changing it around each process start would race with other threads.
            SetErrorMode(GetErrorMode() | SemFailCriticalErrors);
        }
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetErrorMode();

    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);
}
