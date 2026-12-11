namespace DeckFlow.Core.Agent;

/// <summary>Classifies run-root volumes using the operating system's drive information.</summary>
public sealed class DriveInfoAgentRunRootProbe : IAgentRunRootProbe
{
    /// <inheritdoc />
    public AgentRunRootVolume GetVolume(string fullPath)
    {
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
