using System.Diagnostics;
using DeckFlow.Core.Agent;
using Xunit;
using Xunit.Abstractions;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Checks the real run-root probe against platform file systems.</summary>
public sealed class DriveInfoAgentRunRootProbeTests(ITestOutputHelper output)
{
    /// <summary>Checks the Linux temp volume against findmnt's file system type.</summary>
    [LinuxFact]
    public void GetVolume_LinuxTempDirectory_AgreesWithFindmnt()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            using var findmnt = Process.Start(new ProcessStartInfo
            {
                FileName = "findmnt",
                ArgumentList = { "-no", "FSTYPE", "--target", temp.FullName },
                RedirectStandardOutput = true,
                UseShellExecute = false,
            }) ?? throw new InvalidOperationException("findmnt did not start.");
            var type = findmnt.StandardOutput.ReadToEnd().Trim();
            findmnt.WaitForExit();
            Assert.Equal(0, findmnt.ExitCode);
            Assert.False(string.IsNullOrWhiteSpace(type));
            output.WriteLine("Temp filesystem type: {0}", type);

            var volume = new DriveInfoAgentRunRootProbe().GetVolume(temp.FullName);
            if (type is "ext4" or "xfs" or "btrfs")
            {
                Assert.Equal(AgentRunRootVolume.LocalLinux, volume);
            }
            else
            {
                AssertRejected(volume);
            }
        }
        finally
        {
            temp.Delete();
        }
    }

    /// <summary>Rejects the proc and sys file systems on Linux.</summary>
    [LinuxFact]
    public void GetVolume_LinuxProcAndSys_Rejects()
    {
        var probe = new DriveInfoAgentRunRootProbe();

        AssertRejected(probe.GetVolume("/proc"));
        AssertRejected(probe.GetVolume("/sys"));
    }

    /// <summary>Preserves the NTFS classification on Windows.</summary>
    [WindowsNtfsFact]
    public void GetVolume_WindowsNtfsTempDirectory_Accepts()
    {
        Assert.Equal(AgentRunRootVolume.LocalFixedNtfs, new DriveInfoAgentRunRootProbe().GetVolume(Path.GetTempPath()));
    }

    private static void AssertRejected(AgentRunRootVolume volume)
    {
        Assert.NotEqual(AgentRunRootVolume.LocalLinux, volume);
        Assert.NotEqual(AgentRunRootVolume.LocalFixedNtfs, volume);
    }
}
