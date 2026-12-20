namespace DeckFlow.Core.Agent;

/// <summary>Only local fixed NTFS on Windows and allow-listed local Linux mounts with no nested mounts are accepted.</summary>
public enum AgentRunRootVolume
{
    /// <summary>The volume could not be identified as one of the other classifications.</summary>
    Unknown,

    /// <summary>The volume is local, fixed, and formatted as NTFS.</summary>
    LocalFixedNtfs,

    /// <summary>The volume is fixed and uses a file system other than NTFS.</summary>
    NonNtfs,

    /// <summary>The volume is a network drive, including a mapped network drive.</summary>
    Network,

    /// <summary>The visible Linux mount uses ext4, xfs, or btrfs, with no mount below the run root.</summary>
    LocalLinux
}
