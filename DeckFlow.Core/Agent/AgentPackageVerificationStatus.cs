using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>The state of the preview package check.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AgentPackageVerificationStatus>))]
public enum AgentPackageVerificationStatus
{
    /// <summary>The run needs no package observation.</summary>
    NotRequired,

    /// <summary>The Build candidate is incomplete.</summary>
    Deferred,

    /// <summary>Selected evidence witnesses every required package.</summary>
    Verified,

    /// <summary>Selected evidence settles the check with a package not listed.</summary>
    NotListed,

    /// <summary>At least one required package cannot be verified by Spellbook.</summary>
    Unsupported,

    /// <summary>The stored observations do not yield a usable answer.</summary>
    Incomplete,

    /// <summary>The latest attempt failed.</summary>
    Failed,

    /// <summary>The check has yet to make an attempt or a precondition prevents it.</summary>
    NotAttempted,
}
