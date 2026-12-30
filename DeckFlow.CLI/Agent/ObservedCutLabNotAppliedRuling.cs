namespace DeckFlow.CLI.Agent;

/// <summary>A saved ruling skipped or only partly applied by Cut Lab.</summary>
/// <param name="CardName">Card name in the run catalog.</param>
/// <param name="Add">Requested role additions.</param>
/// <param name="Remove">Requested role removals.</param>
/// <param name="ReportedRoles">Roles reported by Cut Lab.</param>
/// <param name="Reason">Reason code for the outcome.</param>
/// <param name="Explanation">Plain-language explanation of the outcome.</param>
/// <param name="MissingAdds">Requested additions absent from the reported roles.</param>
/// <param name="RemainingRemoves">Requested removals still present in the reported roles.</param>
public sealed record ObservedCutLabNotAppliedRuling(
    string CardName,
    IReadOnlyList<string> Add,
    IReadOnlyList<string> Remove,
    IReadOnlyList<string> ReportedRoles,
    string Reason,
    string Explanation,
    IReadOnlyList<string> MissingAdds,
    IReadOnlyList<string> RemainingRemoves);
