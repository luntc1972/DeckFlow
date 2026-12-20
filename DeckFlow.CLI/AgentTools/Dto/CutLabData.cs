using DeckFlow.Core.CutLab;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;

namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Read-only Cut Lab analysis values without interactive session state or card presentation data.</summary>
public sealed record CutLabData(
    string? DeckName,
    int CardCount,
    BoardCounts BoardCounts,
    bool IsLegal,
    IReadOnlyList<string> BannedCardsPresent,
    bool CommanderSelectionRequired,
    IReadOnlyList<string> CommanderChoices,
    IReadOnlyDictionary<string, IReadOnlyList<string>> RoleAssignmentsByCardName,
    IReadOnlyList<CutLabResolvedFloor> ResolvedFloors,
    CutLabStructuralFindingsResult Findings,
    CutLabRoundPlan? RoundPlan,
    CutLabProposalDeltas? InitialProposalDeltas,
    IReadOnlyList<string> Warnings)
{
    /// <summary>Gets the identifier of the Commander ruleset used by the command.</summary>
    public string CommanderRulesetId { get; init; } = string.Empty;

    /// <summary>Gets the effective date of the Commander ruleset used by the command.</summary>
    public DateOnly CommanderRulesetDate { get; init; }
}
