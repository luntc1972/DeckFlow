namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Describes a ruling skipped or only partly applied by Cut Lab.</summary>
/// <param name="Card">The saved card name.</param>
/// <param name="Add">Requested role additions.</param>
/// <param name="Remove">Requested role removals.</param>
/// <param name="ReportedRoles">Roles reported by Cut Lab.</param>
/// <param name="NameChecked">Whether the saved name was checked.</param>
/// <param name="Reason">The reason code for the outcome.</param>
/// <param name="Explanation">A plain-language explanation of the reason.</param>
/// <param name="MissingAdds">Requested additions absent from the reported roles.</param>
/// <param name="RemainingRemoves">Requested removals still present in the reported roles.</param>
public sealed record CutLabNotAppliedRuling(
    string Card,
    IReadOnlyList<string> Add,
    IReadOnlyList<string> Remove,
    IReadOnlyList<string> ReportedRoles,
    bool NameChecked,
    string Reason,
    string Explanation,
    IReadOnlyList<string> MissingAdds,
    IReadOnlyList<string> RemainingRemoves);
