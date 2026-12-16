// Why: ADR-0001 — bracket prompt variants are intentionally decoupled; do not extract shared text.
using System.Text;
using DeckFlow.Core.Commander;
using DeckFlow.Web.Models;

namespace DeckFlow.Web.Services.PromptBuilders.Bracket;

/// <summary>
/// Builds a bracket classification and optional balancer prompt body formatted for Claude.
/// Uses XML-tagged prompt structure per Claude's <c>&lt;bracket_classification&gt;</c> contract.
/// </summary>
internal sealed class ClaudeBracketPromptVariant : IBracketPromptVariant
{
    /// <summary>The AI platform this variant targets.</summary>
    public AiPlatform Platform => AiPlatform.Claude;

    /// <inheritdoc/>
    public string Build(
        CommanderAssessment assessment,
        string? deckName,
        CommanderRuleset ruleset,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(assessment);
        ArgumentNullException.ThrowIfNull(ruleset);

        var builder = new StringBuilder();
        var classifiedTier = ruleset.GetTier(assessment.Floor);
        var tierLabel = $"Bracket {classifiedTier.Number}: {classifiedTier.Name}";

        builder.AppendLine("<bracket_classification>");

        if (!string.IsNullOrWhiteSpace(deckName))
        {
            builder.AppendLine($"<deck_name>{deckName}</deck_name>");
        }

        builder.AppendLine($"<verdict>This deck classifies as {tierLabel}.</verdict>");
        builder.AppendLine();

        builder.AppendLine("<why_this_bracket>");
        builder.AppendLine("WHY THIS BRACKET");
        builder.AppendLine();
        builder.Append(BracketClassificationFactsRenderer.Render(assessment, ruleset));
        builder.AppendLine("</why_this_bracket>");
        builder.AppendLine();

        builder.AppendLine("<recommendation_guidance>");
        builder.AppendLine("When recommending cards, choose only real, Commander-legal cards you are sure exist. If unsure of a card's name or text, say so plainly; do not guess.");
        builder.AppendLine("</recommendation_guidance>");

        // ── Balancer block (only when target is below classified bracket) ───

        if (assessment.TargetTier is int target && assessment.Floor > target)
        {
            var targetTier = ruleset.GetTier(target);
            var targetTierName = targetTier.Name;
            var reasons = assessment.TargetReasons;

            builder.AppendLine();
            builder.AppendLine("<balancer>");
            builder.AppendLine($"<floor_violations heading=\"FLOOR VIOLATIONS — cards that exceed B{target} {targetTierName}\">");
            AppendFloorViolations(builder, reasons);
            builder.AppendLine("</floor_violations>");
            builder.AppendLine();
            builder.AppendLine($"<starter_cuts heading=\"STARTER CUTS to reach B{target} {targetTierName}\">");
            AppendStarterCuts(builder, targetTier, reasons, assessment.Facts.ComboEvidence.Pairs);
            builder.AppendLine("A starting point, not a verdict — use an AI to turn these into power-equivalent swaps.");
            builder.AppendLine("</starter_cuts>");
            builder.AppendLine("</balancer>");
        }

        builder.AppendLine("</bracket_classification>");

        return builder.ToString();
    }

    private static void AppendFloorViolations(StringBuilder builder, IReadOnlyList<CommanderConstraintReason> reasons)
    {
        foreach (var reason in reasons)
        {
            var cards = BracketCardNameList.Join(reason.AffectedCards);
            var text = reason.Code switch
            {
                CommanderConstraintCode.GameChangerTotal => $"{reason.Count} Game Changer{(reason.Count == 1 ? string.Empty : "s")}: {cards}.",
                CommanderConstraintCode.GameChangerCategoryCap => $"{reason.Count} Permanent Fast Mana Game Changer{(reason.Count == 1 ? string.Empty : "s")}: {cards}.",
                CommanderConstraintCode.TwoCardCombo => $"Two-card win combos: {cards}.",
                CommanderConstraintCode.MassLandDenial => $"Mass land denial: {cards}.",
                CommanderConstraintCode.DeclaredExtraTurns => "Declared multi-extra-turn plan.",
                _ => throw new ArgumentOutOfRangeException(nameof(reasons)),
            };
            builder.AppendLine($"- {text}");
        }
    }

    private static void AppendStarterCuts(
        StringBuilder builder,
        CommanderTier tier,
        IReadOnlyList<CommanderConstraintReason> reasons,
        IReadOnlyList<CommanderTwoCardCombo> comboPairs)
    {
        if (tier.MaxGameChangers is int gameChangers && tier.MaxPermanentFastManaGameChangers is int fastMana)
        {
            var limits = fastMana switch
            {
                0 when gameChangers == 0 => "Run no Game Changers.",
                0 => $"Keep at most {gameChangers} Game Changers, none of them Permanent Fast Mana.",
                _ => $"Keep at most {gameChangers} Game Changers, at most {fastMana} of them Permanent Fast Mana.",
            };
            builder.AppendLine($"- {limits}");
        }

        foreach (var reason in reasons)
        {
            switch (reason.Code)
            {
                case CommanderConstraintCode.TwoCardCombo:
                    foreach (var pair in comboPairs)
                    {
                        builder.AppendLine($"- Cut {pair.FirstCard} or {pair.SecondCard}: breaks a two-card win combo.");
                    }
                    break;
                case CommanderConstraintCode.MassLandDenial:
                    builder.AppendLine($"- Remove mass land denial: {BracketCardNameList.Join(reason.AffectedCards)}.");
                    break;
                case CommanderConstraintCode.DeclaredExtraTurns:
                    builder.AppendLine("- Remove the multi-extra-turn plan.");
                    break;
            }
        }
    }
}
