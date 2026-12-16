using System.Text;
using DeckFlow.Core.Commander;

namespace DeckFlow.Web.Services.PromptBuilders.Bracket;

/// <summary>
/// Renders computed classification facts only, shared under the ADR-0001 addendum.
/// </summary>
internal static class BracketClassificationFactsRenderer
{
    /// <summary>
    /// Renders computed facts only; ADR-0001 permits sharing these data-derived lines.
    /// </summary>
    public static string Render(CommanderAssessment assessment, CommanderRuleset ruleset)
    {
        ArgumentNullException.ThrowIfNull(assessment);
        ArgumentNullException.ThrowIfNull(ruleset);

        var builder = new StringBuilder();
        var facts = assessment.Facts;
        var tier = ruleset.GetTier(assessment.Floor);
        var gameChangers = facts.GameChangers;
        if (tier.Number == 5)
        {
            builder.AppendLine($"- {DescribeTierFourExclusion(assessment)}");
        }

        var gameChangerLimit = tier.Number == 5 ? string.Empty
            : $" (B{tier.Number}: {FormatCap(tier.MaxGameChangers)})";
        builder.AppendLine($"- {gameChangers.Count} Game Changer{(gameChangers.Count == 1 ? string.Empty : "s")}{gameChangerLimit}.");
        foreach (var category in gameChangers.GroupBy(card => card.Category).OrderBy(group => group.Key))
        {
            var categoryName = category.Key switch
            {
                CommanderGameChangerCategory.PermanentFastMana => "Permanent Fast Mana",
                CommanderGameChangerCategory.ResourceAdvantage => "Resource Advantage",
                CommanderGameChangerCategory.ComboPieces => "Combo Pieces",
                _ => category.Key.ToString(),
            };
            builder.AppendLine($"  - {categoryName}: {BracketCardNameList.Join(category.Select(card => card.Name))}.");
        }

        var fastManaCount = gameChangers.Count(card => card.Category == CommanderGameChangerCategory.PermanentFastMana);
        var fastManaLimit = tier.Number == 5 ? string.Empty
            : $" (B{tier.Number}: {FormatCap(tier.MaxPermanentFastManaGameChangers)})";
        builder.AppendLine($"- {fastManaCount} Permanent Fast Mana Game Changer{(fastManaCount == 1 ? string.Empty : "s")}{fastManaLimit}.");

        switch (facts.ComboEvidence.Status)
        {
            case CommanderComboEvidenceStatus.Unavailable:
                builder.AppendLine("- Two-card combo detection unavailable.");
                break;
            case CommanderComboEvidenceStatus.CheckedNone:
                builder.AppendLine("- No two-card win combos detected.");
                break;
            case CommanderComboEvidenceStatus.Found:
                foreach (var pair in facts.ComboEvidence.Pairs)
                {
                    builder.AppendLine($"- 2-card win combo: {pair.FirstCard} + {pair.SecondCard}.");
                }
                break;
        }

        if (facts.MassLandDenialCards.Count == 0)
        {
            builder.AppendLine("- No mass land denial detected.");
        }
        else
        {
            var reason = assessment.FloorReasons.Any(item => item.Code == CommanderConstraintCode.MassLandDenial)
                ? " (Bracket 5 floor reason)" : string.Empty;
            builder.AppendLine($"- Mass land denial{reason}: {BracketCardNameList.Join(facts.MassLandDenialCards)}.");
        }

        if (facts.ExtraTurnIntent == CommanderExtraTurnIntent.Declared)
        {
            var reason = assessment.FloorReasons.Any(item => item.Code == CommanderConstraintCode.DeclaredExtraTurns)
                ? " (Bracket 4 floor reason)" : " (requires at least Bracket 4)";
            builder.AppendLine($"- Declared multi-extra-turn plan{reason}.");
        }
        else if (assessment.ReviewExtraTurnCards.Count > 0)
        {
            builder.AppendLine($"- Extra-turn cards for review: {BracketCardNameList.Join(assessment.ReviewExtraTurnCards)}.");
        }

        foreach (var finding in assessment.BanFindings)
        {
            builder.AppendLine($"- Commander ban finding: {finding.CardName} ({finding.Placement}).");
        }

        if (assessment.IsProvisional)
        {
            builder.AppendLine("- Provisional floor: a complete two-card combo could raise this floor.");
        }

        builder.AppendLine($"- Commander ruleset effective {ruleset.EffectiveDate:yyyy-MM-dd}.");
        return builder.ToString();
    }

    internal static string DescribeTierFourExclusion(CommanderAssessment assessment)
    {
        var reasons = assessment.FloorReasons.Select(reason => reason.Code switch
        {
            CommanderConstraintCode.GameChangerTotal => "Game Changer count",
            CommanderConstraintCode.GameChangerCategoryCap => "Permanent Fast Mana",
            CommanderConstraintCode.TwoCardCombo => "two-card win combos",
            CommanderConstraintCode.MassLandDenial => "mass land denial",
            CommanderConstraintCode.DeclaredExtraTurns => "a declared multi-extra-turn plan",
            _ => reason.Code.ToString()
        }).Distinct();

        return $"Tier 4 is ruled out by {string.Join("; ", reasons)}.";
    }

    private static string FormatCap(int? cap) => cap switch
    {
        null => "no cap",
        0 => "none",
        _ => $"at most {cap}",
    };
}
