namespace DeckFlow.Core.Agent;

/// <summary>Volume classifications used to admit or reject a private run root.</summary>
public enum AgentRunRootVolume
{
    /// <summary>The volume could not be identified as one of the other classifications.</summary>
    Unknown,

    /// <summary>The volume is local, fixed, and formatted as NTFS.</summary>
    LocalFixedNtfs,

    /// <summary>The volume is fixed and uses a file system other than NTFS.</summary>
    NonNtfs,

    /// <summary>The volume is a network drive, including a mapped network drive.</summary>
    Network
}
