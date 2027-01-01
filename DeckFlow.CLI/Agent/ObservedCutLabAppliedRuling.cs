namespace DeckFlow.CLI.Agent;

/// <summary>A saved ruling satisfied by Cut Lab's reported roles.</summary>
/// <param name="CardName">Card name in the run catalog.</param>
/// <param name="Add">Requested role additions.</param>
/// <param name="Remove">Requested role removals.</param>
/// <param name="ReportedRoles">Roles reported by Cut Lab.</param>
public sealed record ObservedCutLabAppliedRuling(
    string CardName,
    IReadOnlyList<string> Add,
    IReadOnlyList<string> Remove,
    IReadOnlyList<string> ReportedRoles);
