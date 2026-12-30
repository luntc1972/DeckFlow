using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.CutLab;

namespace DeckFlow.CLI.AgentTools.Rulings;

internal static class CutLabRulingsReport
{
    /// <summary>Classifies saved rulings using the pool and roles reported by Cut Lab.</summary>
    public static CutLabDeckRulings Build(string deckName, string rulingsFolder,
        IReadOnlyList<DeckRuling> rulings, CutLabAnalysisFacts facts)
    {
        var (applied, notApplied) = BuildRows(rulings, facts);
        return new CutLabDeckRulings(deckName, rulingsFolder, applied, notApplied);
    }

    /// <summary>Classifies saved rulings in saved order without deck or folder metadata.</summary>
    internal static (IReadOnlyList<CutLabAppliedRuling> Applied, IReadOnlyList<CutLabNotAppliedRuling> NotApplied)
        BuildRows(IReadOnlyList<DeckRuling> rulings, CutLabAnalysisFacts facts)
    {
        var pool = facts.State?.Pool ?? [];
        var poolNames = pool.Select(card => CutLabCardNames.Normalize(card.Name)).ToHashSet(CutLabCardNames.Comparer);
        var commanders = pool.Where(card => card.IsCommander)
            .Select(card => CutLabCardNames.Normalize(card.Name)).ToHashSet(CutLabCardNames.Comparer);
        if (facts.State is { } state)
        {
            commanders.Add(CutLabCardNames.Normalize(state.Commander));
        }

        var rolesByCard = CutLabCardNames.ToLastWinsDictionary(facts.RoleAssignmentsByCardName,
            entry => entry.Key, entry => entry.Value);
        var applied = new List<CutLabAppliedRuling>();
        var notApplied = new List<CutLabNotAppliedRuling>();
        foreach (var ruling in rulings)
        {
            string name = CutLabCardNames.Normalize(ruling.Name);
            IReadOnlyList<string> roles = rolesByCard.GetValueOrDefault(name) ?? [];
            var missingAdds = ruling.Add.Except(roles, StringComparer.Ordinal).ToArray();
            var remainingRemoves = ruling.Remove.Intersect(roles, StringComparer.Ordinal).ToArray();

            // Why: Eligibility takes precedence over role matches, then the most specific failure wins.
            (string? reason, string explanation) = name switch
            {
                _ when commanders.Contains(name) => ("commander", "Cut Lab does not change commander roles."),
                _ when !poolNames.Contains(name) => ("not-in-deck", "The card is missing from the analyzed pool."),
                _ when roles.Count == 0 => ("no-roles", "Cut Lab reported no roles for the card."),
                _ when missingAdds.Length == 0 && remainingRemoves.Length == 0 => (null, string.Empty),
                _ when missingAdds.Any(role => !CutLabRoleKeys.IsApplicable(role, facts.ActiveTriggerFamilies)) =>
                    ("no-trigger-family", "Cut Lab adds enablers only when the deck has an active trigger family."),
                _ when ruling.Add.Contains(CutLabRoleKeys.InteractionTargeted) && ruling.Add.Contains(CutLabRoleKeys.InteractionMass) =>
                    ("interaction-conflict", "The ruling asks Cut Lab to add both kinds of interaction."),
                _ => ("changed-by-cut-lab", "Cut Lab's reported roles do not reflect every requested change."),
            };

            if (reason is null)
            {
                applied.Add(new CutLabAppliedRuling(ruling.Name, ruling.Add, ruling.Remove, roles, ruling.NameChecked));
            }
            else
            {
                notApplied.Add(new CutLabNotAppliedRuling(ruling.Name, ruling.Add, ruling.Remove, roles,
                    ruling.NameChecked, reason, explanation, missingAdds, remainingRemoves));
            }
        }

        return (applied, notApplied);
    }
}
