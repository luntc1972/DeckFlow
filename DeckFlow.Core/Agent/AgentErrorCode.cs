namespace DeckFlow.Core.Agent;

/// <summary>
/// Stable v1 contract error identifiers.
/// </summary>
public enum AgentErrorCode
{
    /// <summary>Hard criteria conflict.</summary>
    ContradictoryConstraints = 0,

    /// <summary>Hard criterion cannot be verified.</summary>
    UnsupportedHardCriterion = 1,

    /// <summary>Explicit user authority is required.</summary>
    UserAuthorizationRequired = 2,

    /// <summary>Budget limits cannot be overridden at initialization.</summary>
    BudgetOverrideForbidden = 3,

    /// <summary>Provider or data permission is not supported.</summary>
    UnsupportedProvider = 4,

    /// <summary>Goal or unit is not supported.</summary>
    UnsupportedGoal = 5,

    /// <summary>Candidate pool violates the mode contract.</summary>
    UnsupportedPool = 6,

    /// <summary>The user budget file is absent.</summary>
    MissingUserBudgetFile = 7,

    /// <summary>The user budget file has invalid limits or provenance.</summary>
    InvalidUserBudget = 8,

    /// <summary>An observation exceeded the nested provider request cap.</summary>
    NestedRequestCap = 9,

    /// <summary>The run input is missing or structurally invalid.</summary>
    InvalidRunInput = 10,

    /// <summary>The run root must be fully qualified and on local fixed NTFS on Windows or on ext4, xfs, or btrfs on Linux with no mount below it. On Unix, store directories must have no group or other permission bits.</summary>
    RunRootRejected = 11,

    /// <summary>A run ID or storage path escapes the permitted path rules.</summary>
    PathTraversal = 12,

    /// <summary>The run or its state file is locked after bounded retries.</summary>
    RunLocked = 13,

    /// <summary>Committed state or referenced content failed validation.</summary>
    StateCorrupt = 14,

    /// <summary>No committed state or requested blob exists at the permitted path.</summary>
    StateMissing = 15,

    /// <summary>The storage operation failed because of an I/O or access error.</summary>
    RunStorageFailure = 16,

    /// <summary>The operation would exceed a sealed budget limit.</summary>
    BudgetExhausted = 17,

    /// <summary>The run has reached its sealed deadline.</summary>
    DeadlineExpired = 18,

    /// <summary>The expected revision is no longer the current revision.</summary>
    StaleRevision = 19,

    /// <summary>The run has already been finalized.</summary>
    RunFinalized = 20,

    /// <summary>The run already has committed state.</summary>
    RunAlreadyExists = 21,

    /// <summary>The requested revision does not exist in the run.</summary>
    RevisionNotFound = 22,

    /// <summary>The requested reservation does not exist in the run.</summary>
    ReservationNotFound = 23,

    /// <summary>The parent run has no valid committed state in the same run root.</summary>
    ParentRunNotFound = 24,

    /// <summary>The requested observation is outside the session allowlist.</summary>
    ObservationUnsupported = 25,

    /// <summary>The requested knowledge source or its context differs from the sealed source.</summary>
    ObservationSourceMismatch = 26,

    /// <summary>The observation failed during tool execution.</summary>
    ObservationFailed = 27,

    /// <summary>The provider timed out before the run deadline.</summary>
    ObservationTimedOut = 28,

    /// <summary>The caller cancelled the observation before the run deadline.</summary>
    ObservationCancelled = 29,

    /// <summary>An imported card name did not resolve to a canonical Scryfall identity.</summary>
    UnresolvedImportName = 30,

    /// <summary>A card-facts observation exceeded the permitted input count.</summary>
    CardFactsCardinality = 31,

    /// <summary>An inferred revision attempted to change a sealed user-confirmed intent.</summary>
    UserConfirmedIntentImmutable = 32,

    /// <summary>The selected revision does not establish preservation of every required combo package.</summary>
    RequiredPackageUnverified = 33,

    /// <summary>The sealed Game Changer cap cannot be verified before starting the operation.</summary>
    GameChangerCapUnknown = 34,

    /// <summary>The merged locked and required Game Changers alone exceed the sealed cap.</summary>
    RequiredGameChangersExceedCap = 35,

    /// <summary>The change set has invalid entries or exceeds the sealed batch limits.</summary>
    InvalidChangeSet = 36,

    /// <summary>The requested revision preview does not exist.</summary>
    RevisionPreviewNotFound = 37,

    /// <summary>The proposal failed a validation or evaluation gate.</summary>
    RevisionRejected = 38,

    /// <summary>Required revision evidence was absent or could not be verified.</summary>
    RevisionEvidenceMissing = 39,

    /// <summary>The proposal was evaluated for exploration only.</summary>
    RevisionExplorationOnly = 40,

    /// <summary>The revisions do not have compatible comparison evidence.</summary>
    RevisionNotComparable = 41,

    /// <summary>No valid evaluated revision is available for finalization.</summary>
    NoEligibleRevision = 42,

    /// <summary>Sealed constraints prove that revision changes cannot produce a legal deck.</summary>
    BlockedInfeasible = 43,

    /// <summary>The requested operation is unavailable in the run's mode.</summary>
    AnalyzeOperationUnavailable = 44,

    /// <summary>The version would exceed the run's sealed lineage depth.</summary>
    LineageDepthExceeded = 45,

    /// <summary>The version lineage loops or does not reach the initial revision.</summary>
    LineageCycle = 46,

    /// <summary>The import is missing authorization for this run and input content.</summary>
    ImportNotAuthorized = 47,

    /// <summary>The imported commander set differs from the run's sealed commanders.</summary>
    ImportCommanderMismatch = 48,

    /// <summary>A RoleCount goal names a subject outside the configured role keys.</summary>
    UnsupportedRoleCountSubject = 49,

    /// <summary>The requested run mode is unavailable.</summary>
    UnsupportedMode = 50,

    /// <summary>One or more initial-deck card names could not be resolved.</summary>
    UnresolvedCards = 51,

    /// <summary>The deck does not have one or two commanders.</summary>
    InvalidDeck = 52,

    /// <summary>The proposal already has a recorded decision.</summary>
    ProposalAlreadyDecided = 53,
    /// <summary>Card rulings are unavailable for this run.</summary>
    RulingsUnavailable = 54,

    /// <summary>An agent save would replace a ruling the owner saved.</summary>
    OwnerRulingProtected = 55
}
