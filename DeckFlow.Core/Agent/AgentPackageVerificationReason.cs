using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>A closed set of reasons for the preview package check.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AgentPackageVerificationReason>))]
public enum AgentPackageVerificationReason
{
    /// <summary>A package requires multiple copies of a card.</summary>
    QuantityAboveOne,

    /// <summary>A package specifies required conditions.</summary>
    RequiredConditionsPresent,

    /// <summary>Stored observations disagree.</summary>
    Conflict,

    /// <summary>Spellbook coverage differs from the candidate.</summary>
    CoverageNotExact,

    /// <summary>The result scan did not complete.</summary>
    ScanIncomplete,

    /// <summary>The latest successful attempt cannot be selected.</summary>
    EvidenceNotUsable,

    /// <summary>The observation failed.</summary>
    ProviderFailure,

    /// <summary>The observation exceeded its provider request cap.</summary>
    NestedRequestLimit,

    /// <summary>The observation reached the run deadline.</summary>
    DeadlineDuringCall,

    /// <summary>The preview base is no longer current.</summary>
    BaseNotCurrent,

    /// <summary>A gate outside package verification failed.</summary>
    OtherGateFailed,

    /// <summary>A package card differs from the sealed quantities or zones.</summary>
    PackageCardsMissing,

    /// <summary>A candidate card has no committed catalog name.</summary>
    CardNameMissing,

    /// <summary>Distinct candidate cards share a catalog name.</summary>
    CardNameDuplicate,

    /// <summary>The run does not authorize the Spellbook observation.</summary>
    NoSpellbookPermission,

    /// <summary>The run has no Observation remaining.</summary>
    NoObservationBudget,

    /// <summary>The observation was refused before any request or charge.</summary>
    ObservationRefused,

    /// <summary>An Observation was charged but its result could not be recorded.</summary>
    ObservationNotRecorded,
}
