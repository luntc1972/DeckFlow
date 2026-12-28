namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Reports the outcome of the saved rulings for a Cut Lab run.</summary>
/// <param name="DeckName">The saved deck name.</param>
/// <param name="RulingsFolder">The absolute path to the rulings folder.</param>
/// <param name="Applied">Rulings satisfied by the reported roles, in saved order.</param>
/// <param name="NotApplied">Rulings skipped or only partly applied, in saved order.</param>
public sealed record CutLabDeckRulings(
    string DeckName,
    string RulingsFolder,
    IReadOnlyList<CutLabAppliedRuling> Applied,
    IReadOnlyList<CutLabNotAppliedRuling> NotApplied);
