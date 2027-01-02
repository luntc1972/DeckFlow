namespace DeckFlow.Core.Goldfish;

public static partial class GoldfishCardProfiler
{
    private static GoldfishCard.Mana IndependentSagaMana(string[] frontLines)
    {
        GoldfishCard.ManaColor colors = default;
        foreach (string line in frontLines)
        {
            if (line.Length == "{T}: Add {C}.".Length && line.StartsWith("{T}: Add {", StringComparison.Ordinal)
                && line.EndsWith("}.", StringComparison.Ordinal))
            {
                colors |= GoldfishCostParser.Color(line[^3].ToString());
            }
        }
        return colors == default ? default : new GoldfishCard.Mana(colors, 1);
    }

    internal static GoldfishCard BindSaga(GoldfishCard card, GoldfishCardRuleReader.Definition definition,
        string frontOracle, int frontCount)
    {
        var saga = definition.Saga!;
        string[] raw = OracleLines(frontOracle);
        var covered = card.Lines.ToArray();
        bool valid = card.IsLand == saga.Land && card.IsSaga && card.Types.HasFlag(GoldfishCard.CardType.Enchantment)
            && !GoldfishRuleOwnership.HasExclusiveModel(card)
            && !raw.Any(line => line.StartsWith("Read ahead", StringComparison.OrdinalIgnoreCase))
            && raw.Count(line => line.Contains(" — ", StringComparison.Ordinal)) == saga.Chapters.Select(chapter => chapter.Line).Distinct().Count();
        foreach (var chapter in saga.Chapters.DistinctBy(chapter => chapter.Line))
        {
            // The ordinary reader strips quoted grants. Verify each exact raw chapter as
            // well as its unique stripped position before claiming any line.
            string normalized = RuleLine(chapter.Line);
            int index = Array.FindIndex(covered, 0, frontCount,
                line => GoldfishReadingReader.NormalizeLine(line.Text) == normalized);
            if (raw.Count(line => line == chapter.Line) != 1 || index < 0
                || covered[index].Status != GoldfishLineStatus.Unread || card.EffectLineIndexes.Contains(index)
                || covered.Take(frontCount).Count(line => GoldfishReadingReader.NormalizeLine(line.Text) == normalized) != 1)
            {
                valid = false;
                break;
            }
            covered[index] = covered[index] with
            {
                Status = chapter.Action == GoldfishChapterAction.CopyToken ? GoldfishLineStatus.PartlyRead : GoldfishLineStatus.Read,
            };
        }
        if (!valid)
        {
            if (definition.Local)
            {
                throw new InvalidDataException($"{definition.Path} saga.chapters — {card.Name} requires a complete set of unclaimed Saga chapters on the expected card type.");
            }
            return card;
        }
        return card with
        {
            Saga = saga,
            IsModelled = true,
            SimulationNote = definition.Note,
            Lines = Array.AsReadOnly(covered),
        };
    }
}
