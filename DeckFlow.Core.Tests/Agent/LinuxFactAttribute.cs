using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Runs a test only on Linux.</summary>
internal sealed class LinuxFactAttribute : FactAttribute
{
    /// <summary>Skips Linux-specific tests on other operating systems.</summary>
    public LinuxFactAttribute()
    {
        if (!OperatingSystem.IsLinux())
        {
            Skip = "This test requires Linux.";
        }
    }
}
