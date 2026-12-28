namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Describes a ruling satisfied by the reported roles.</summary>
/// <param name="Card">The saved card name.</param>
/// <param name="Add">Requested role additions.</param>
/// <param name="Remove">Requested role removals.</param>
/// <param name="ReportedRoles">Roles reported by Cut Lab.</param>
/// <param name="NameChecked">Whether the saved name was checked.</param>
public sealed record CutLabAppliedRuling(
    string Card,
    IReadOnlyList<string> Add,
    IReadOnlyList<string> Remove,
    IReadOnlyList<string> ReportedRoles,
    bool NameChecked);
