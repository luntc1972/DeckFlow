namespace DeckFlow.Core.Agent;

/// <summary>Why a sealed goldfish setting could not be used.</summary>
public enum AgentGoldfishSettingsRejectionReason
{
    /// <summary>The setting was absent or blank.</summary>
    Missing,

    /// <summary>The setting could not be read as a 32-bit integer.</summary>
    InvalidInteger,

    /// <summary>The setting fell outside its inclusive bounds.</summary>
    OutOfRange,

    /// <summary>The package identifier did not match a package in the run spec.</summary>
    UnknownPackage
}
