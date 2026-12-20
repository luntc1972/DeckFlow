using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Runs a test only on Windows with an NTFS temp drive.</summary>
internal sealed class WindowsNtfsFactAttribute : FactAttribute
{
    /// <summary>Skips the test when Windows or an NTFS temp drive is unavailable.</summary>
    public WindowsNtfsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "This test requires Windows.";
        }
        else
        {
            var tempRoot = Path.GetPathRoot(Path.GetTempPath());
            var drive = DriveInfo.GetDrives()
                .FirstOrDefault(drive => string.Equals(drive.Name, tempRoot, StringComparison.OrdinalIgnoreCase));
            if (!string.Equals(drive?.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
            {
                Skip = "This test requires an NTFS temp drive.";
            }
        }
    }
}
