namespace DeckFlow.Core.Agent;

/// <summary>Classifies run-root volumes using Windows drive information or the Linux mount table.</summary>
public sealed class DriveInfoAgentRunRootProbe : IAgentRunRootProbe
{
    /// <inheritdoc />
    public AgentRunRootVolume GetVolume(string fullPath)
    {
        if (OperatingSystem.IsLinux())
        {
            try
            {
                return LinuxAgentRunRootMounts.Classify(File.ReadAllBytes("/proc/self/mountinfo"), fullPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return AgentRunRootVolume.Unknown;
            }
        }

        if (!OperatingSystem.IsWindows())
        {
            return AgentRunRootVolume.Unknown;
        }

        var root = Path.GetPathRoot(fullPath);
        if (string.IsNullOrEmpty(root))
        {
            return AgentRunRootVolume.Unknown;
        }

        try
        {
            var drive = new DriveInfo(root);
            return drive.DriveType switch
            {
                DriveType.Network => AgentRunRootVolume.Network,
                DriveType.Fixed when string.Equals(drive.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase)
                    => AgentRunRootVolume.LocalFixedNtfs,
                DriveType.Fixed => AgentRunRootVolume.NonNtfs,
                _ => AgentRunRootVolume.Unknown,
            };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return AgentRunRootVolume.Unknown;
        }
    }
}
