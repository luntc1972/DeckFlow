using System.Text.Json.Serialization;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.CutLab;

/// <summary>
/// Serializable working-session envelope for an imported Cut Lab pool, its package/lock state,
/// and the declared deck intent that travels with the session.
/// </summary>
public sealed record CutLabState
{
    /// <summary>Bracket scale recorded when the session was created or saved. Older sessions omit it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ManabaseBaselineScale? BracketScale { get; init; }

    /// <summary>Resolved commander name for the working session, or empty when unknown.</summary>
    public string Commander { get; init; } = string.Empty;

    /// <summary>
    /// Imported pool cards, including commander identity and lock/package assignment state. Pool is
    /// immutable for the session: cuts are recorded in <see cref="Decisions"/>, never by removing a
    /// pool entry, and the working list is derived via CutLabWorkingList.Derive so restore is lossless.
    /// </summary>
    public IReadOnlyList<CutLabPoolCard> Pool { get; init; } = [];

    /// <summary>Named packages that can lock or unlock their assigned member cards as a unit.</summary>
    public IReadOnlyList<CutLabPackage> Packages { get; init; } = [];

    /// <summary>
    /// Persisted decision log for accepted, rejected, and deferred cut outcomes. Bounded on
    /// deserialize, and the empty initializer keeps pre-103 JSON blobs deserializing cleanly.
    /// </summary>
    public IReadOnlyList<CutLabDecision> Decisions { get; init; } = [];

    /// <summary>
    /// Persisted per-name copy deltas applied after whole-entry decisions, and the empty
    /// initializer keeps pre-106 JSON blobs deserializing cleanly.
    /// </summary>
    public IReadOnlyList<CutLabQuantityAdjustment> QuantityAdjustments { get; init; } = [];

    /// <summary>Per-card role edits; missing JSON deserializes to empty, which is expected.</summary>
    public IReadOnlyList<CutLabRoleOverride> RoleOverrides { get; init; } = [];

    /// <summary>
    /// Original imported deck entries captured once at intake and preserved as the immutable
    /// baseline for builder-compatible add/cut export.
    /// </summary>
    public IReadOnlyList<CutLabOriginalEntry> OriginalEntries { get; init; } = [];

    /// <summary>
    /// Original-pool compact numeric baseline snapshot computed once at pool intake and persisted
    /// with the working session, or <see langword="null"/> when not yet captured.
    /// </summary>
    public CutLabMetricSnapshot? BaselineSnapshot { get; init; }

    /// <summary>Fingerprint of the healthy final roles and inputs used for the original-pool baseline.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BaselineRoleSource { get; init; }

    /// <summary>Original-pool actual land count paired with <see cref="BaselineSnapshot"/>, missing JSON deserializes to <see langword="null"/>, which is expected.</summary>
    public int? BaselineActualLands { get; init; }

    /// <summary>Original-pool target land count paired with <see cref="BaselineSnapshot"/>, missing JSON deserializes to <see langword="null"/>, which is expected.</summary>
    public double? BaselineTargetLands { get; init; }

    /// <summary>
    /// User-adjusted role floors plus their user-set flags. Derived defaults are recomputed per POST,
    /// never persisted, and the empty initializer keeps pre-102 JSON blobs deserializing cleanly.
    /// </summary>
    public IReadOnlyList<CutLabRoleFloor> RoleFloors { get; init; } = [];

    /// <summary>
    /// User-adjusted turn goals for the three existing by-turn metrics, and the default initializer
    /// keeps pre-104 JSON blobs deserializing cleanly with seeded turn targets.
    /// </summary>
    public CutLabGoalSettings Goals { get; init; } = new();

    /// <summary>Whether the stored goals were explicitly customized; null for unknown provenance.</summary>
    public bool? GoalsCustomized { get; init; }

    /// <summary>Declared target intent for the finished 100-card deck.</summary>
    public CutLabIntent Intent { get; init; } = new();
}
