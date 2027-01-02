namespace DeckFlow.Core.Goldfish;

public sealed partial class GoldfishCardRules
{
    // These bundled roles describe an entire mana-only face, including quoted grants,
    // costs and riders. Never infer coverage from the name or a matching first sentence.
    private static GoldfishCard ReadPrintedMana(GoldfishCard card, GoldfishCardRuleReader.Definition definition,
        int frontCount, string frontOracle)
    {
        if (definition.Local || !definition.Enabled || definition.ManaOracle is not { } printed
            || !card.IsModelled || card.EffectLineIndexes.Count != 0 || frontCount == 0
            || card.Ritual != definition.Ritual || card.ChargeMana != definition.ChargeMana
            || card.DamageManaColors != definition.DamageManaColors
            || (card.Ritual is null && !card.ChargeMana && card.DamageManaColors == GoldfishCard.ManaColor.None)
            || frontOracle.ReplaceLineEndings("\n") != printed)
        {
            return card;
        }

        string[] raw = printed.Split('\n');
        if (raw.Length != frontCount)
        {
            return card;
        }
        var lines = card.Lines.ToArray();
        for (int i = 0; i < frontCount; i++)
        {
            if (GoldfishCardProfiler.RuleLine(raw[i]) != GoldfishReadingReader.NormalizeLine(lines[i].Text)
                || lines[i].Status == GoldfishLineStatus.Approximate)
            {
                return card;
            }
            lines[i] = lines[i] with { Status = GoldfishLineStatus.Read };
        }
        return card with { Lines = lines };
    }
}
