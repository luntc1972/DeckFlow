using DeckFlow.Web.Services.Modular;

namespace DeckFlow.Web.Models.DeckModules;

/// <summary>Interaction spells attributed to one configuration module.</summary>
public sealed record ConfigurationModuleInteractionCount
{
    /// <summary>Gets the module that supplied the counted spells.</summary>
    public required ConfigurationModuleKind ModuleKind { get; init; }

    /// <summary>Gets the stable display name for the module.</summary>
    public required string ModuleName { get; init; }

    /// <summary>Gets the number of interaction spells supplied by the module.</summary>
    public required int InteractionCount { get; init; }
}

/// <summary>Bracket and Game Changer signals detected for one compiled configuration.</summary>
public sealed record ConfigurationSignalSummary
{
    /// <summary>Gets the minimum Commander bracket supported by the available evidence.</summary>
    public required int BracketNumber { get; init; }

    /// <summary>Gets catalogued Game Changers detected in the active deck.</summary>
    public IReadOnlyList<string> GameChangers { get; init; } = Array.Empty<string>();

    /// <summary>Gets the total number of detected Game Changers.</summary>
    public required int GameChangerCount { get; init; }

    /// <summary>Gets the number of detected Permanent Fast Mana Game Changers.</summary>
    public required int PermanentFastManaGameChangerCount { get; init; }

    /// <summary>Gets the number of detected Game Changers by ruleset category name.</summary>
    public IReadOnlyDictionary<string, int> GameChangerCategoryCounts { get; init; } = new Dictionary<string, int>();

    /// <summary>Gets catalogued mass-land-denial cards detected in the active deck.</summary>
    public IReadOnlyList<string> MassLandDenialCards { get; init; } = Array.Empty<string>();

    /// <summary>Gets catalogued extra-turn cards detected in the active deck.</summary>
    public IReadOnlyList<string> ExtraTurnCards { get; init; } = Array.Empty<string>();

    /// <summary>Gets the Commander combo evidence status name.</summary>
    public required string ComboEvidenceStatus { get; init; }

    /// <summary>Gets whether missing evidence could raise the bracket floor.</summary>
    public required bool IsProvisional { get; init; }

    /// <summary>Gets the constraint codes that set the bracket floor.</summary>
    public IReadOnlyList<string> FloorReasonCodes { get; init; } = Array.Empty<string>();

    /// <summary>Gets the identifier of the Commander ruleset used for assessment.</summary>
    public required string RulesetId { get; init; }

    /// <summary>Gets the ISO effective date of the Commander ruleset used for assessment.</summary>
    public required string RulesetEffectiveDate { get; init; }

    /// <summary>Gets interaction counts for each module when analyzed spells were available.</summary>
    public IReadOnlyList<ConfigurationModuleInteractionCount> InteractionsByModule { get; init; } = Array.Empty<ConfigurationModuleInteractionCount>();

    /// <summary>Gets whether interaction attribution had analyzed-spell data to measure.</summary>
    public bool InteractionAttributionAvailable { get; init; }

    /// <summary>Gets the optional player-declared bracket disclosure.</summary>
    public ConfigurationDeclaredDisclosure? Declared { get; init; }
}

/// <summary>Player-declared configuration disclosure.</summary>
public sealed record ConfigurationDeclaredDisclosure
{
    /// <summary>Gets the declared profile display label.</summary>
    public required string Profile { get; init; }

    /// <summary>Gets the player text exactly as typed; it is disclosure, not a computed judgement, and must never be paraphrased, trimmed, truncated, or re-cased.</summary>
    public required string PlayPlan { get; init; }

    /// <summary>Gets whether the configuration has a declaration.</summary>
    public required bool IsDeclared { get; init; }

    /// <summary>Gets the optional neutral note when the declared profile and bracket rubric differ.</summary>
    public string? ProfileDisagreementNote { get; init; }
}
