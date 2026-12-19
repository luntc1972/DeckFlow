using DeckFlow.Core.Commander;

namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>The Commander bracket assessment for the submitted deck.</summary>
public sealed record BracketData
{
    /// <summary>Gets the identifier of the ruleset used for classification.</summary>
    public string RulesetId { get; init; } = string.Empty;

    /// <summary>Gets the effective date of the ruleset.</summary>
    public DateOnly EffectiveDate { get; init; }

    /// <summary>Gets the lowest bracket supported by the deck evidence.</summary>
    public int Floor { get; init; }

    /// <summary>Gets whether unavailable combo evidence makes the floor provisional.</summary>
    public bool IsProvisional { get; init; }

    /// <summary>Gets the constraints that set the deck's floor.</summary>
    public IReadOnlyList<CommanderConstraintReason> FloorReasons { get; init; } = [];

    /// <summary>Gets the constraints the deck exceeds at the requested bracket.</summary>
    public IReadOnlyList<CommanderConstraintReason> TargetReasons { get; init; } = [];

    /// <summary>Gets the requested bracket, if supplied.</summary>
    public int? TargetTier { get; init; }

    /// <summary>Gets banned cards and where they appear in the deck.</summary>
    public IReadOnlyList<CommanderBanFinding> BanFindings { get; init; } = [];

    /// <summary>Gets the extra-turn cards flagged for review.</summary>
    public IReadOnlyList<string> ReviewExtraTurnCards { get; init; } = [];

    /// <summary>Gets the deck import warning, if any.</summary>
    public string? ImportWarning { get; init; }
}
