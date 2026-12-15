namespace DeckFlow.Core.Commander;

/// <summary>Applies the same constraints to floor and target tiers.</summary>
internal static class CommanderConstraintChecks
{
    internal static IReadOnlyList<CommanderConstraintReason> Check(CommanderDeckFacts facts, CommanderTier tier)
    {
        var reasons = new List<CommanderConstraintReason>();
        AddReason(CheckGameChangerTotal(facts, tier));
        reasons.AddRange(CheckGameChangerCategoryCaps(facts, tier));
        AddReason(CheckTwoCardCombos(facts, tier));
        AddReason(CheckMassLandDenial(facts, tier));
        AddReason(CheckDeclaredExtraTurns(facts, tier));
        return reasons.AsReadOnly();

        void AddReason(CommanderConstraintReason? reason)
        {
            if (reason is not null)
            {
                reasons.Add(reason);
            }
        }
    }

    private static CommanderConstraintReason? CheckGameChangerTotal(CommanderDeckFacts facts, CommanderTier tier)
    {
        if (tier.MaxGameChangers is not int limit || facts.GameChangers.Count <= limit)
        {
            return null;
        }

        var cards = Array.AsReadOnly(facts.GameChangers.Select(card => card.Name).ToArray());
        return new CommanderConstraintReason(CommanderConstraintCode.GameChangerTotal, cards, cards.Count, limit);
    }

    private static IEnumerable<CommanderConstraintReason> CheckGameChangerCategoryCaps(
        CommanderDeckFacts facts, CommanderTier tier)
    {
        (CommanderGameChangerCategory Category, int? Limit)[] caps =
            [(CommanderGameChangerCategory.PermanentFastMana, tier.MaxPermanentFastManaGameChangers)];

        foreach (var (category, cap) in caps)
        {
            if (cap is not int limit)
            {
                continue;
            }

            var cards = facts.GameChangers.Where(card => card.Category == category).Select(card => card.Name).ToArray();
            if (cards.Length > limit)
            {
                yield return new CommanderConstraintReason(
                    CommanderConstraintCode.GameChangerCategoryCap, Array.AsReadOnly(cards), cards.Length, limit, category);
            }
        }
    }

    private static CommanderConstraintReason? CheckTwoCardCombos(CommanderDeckFacts facts, CommanderTier tier)
    {
        if (tier.TwoCardCombosAllowed || facts.ComboEvidence.Status != CommanderComboEvidenceStatus.Found)
        {
            return null;
        }

        var pairs = facts.ComboEvidence.Pairs;
        var cards = pairs.SelectMany(pair => new[] { pair.FirstCard, pair.SecondCard })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new CommanderConstraintReason(
            CommanderConstraintCode.TwoCardCombo, Array.AsReadOnly(cards), pairs.Count, 0);
    }

    private static CommanderConstraintReason? CheckMassLandDenial(CommanderDeckFacts facts, CommanderTier tier)
    {
        var cards = facts.MassLandDenialCards;
        return !tier.MassLandDenialAllowed && cards.Count > 0
            ? new CommanderConstraintReason(CommanderConstraintCode.MassLandDenial, cards, cards.Count, 0)
            : null;
    }

    private static CommanderConstraintReason? CheckDeclaredExtraTurns(CommanderDeckFacts facts, CommanderTier tier)
    {
        return !tier.DeclaredMultiExtraTurnPlanAllowed && facts.ExtraTurnIntent == CommanderExtraTurnIntent.Declared
            ? new CommanderConstraintReason(CommanderConstraintCode.DeclaredExtraTurns, facts.ExtraTurnCards, 1, 0)
            : null;
    }
}
