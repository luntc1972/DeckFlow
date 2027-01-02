using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishCardRuleReader
{
    internal sealed record RestrictedTap(string Normal, string Boosted, Mana Output);

    private RestrictedTap ReadRestrictedMana(JsonElement item)
    {
        const string At = "restrictedMana";
        Fields(item, At, "color", "amount", "spells");
        Text(item, "spells", At, "instantOrSorcery");
        var color = TypedChoice<ManaColor>(item, "color", At,
            [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green, ManaColor.Colorless]);
        int amount = Count(item, "amount", At, 10);
        if (amount < 2)
        {
            Error(At + ".amount", "the restricted mode must produce more than one mana");
        }
        string pip = ManaPip(color);
        string pips = string.Concat(Enumerable.Repeat(pip, amount));
        return new($"{{T}}: Add {pip}.", $"{{T}}: Add {pips}. Spend this mana only to cast instant and sorcery spells.",
            new Mana(color, amount) { InstantOrSorceryOnly = true });
    }
}

public sealed partial class GoldfishCardRules
{
    private static GoldfishCard BindRestrictedMana(GoldfishCard card, GoldfishCardRuleReader.Definition definition,
        GoldfishCardRuleReader.RestrictedTap tap, int frontCount, string frontOracle)
    {
        var raw = frontOracle.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var lines = card.Lines.ToArray();
        int IndexOf(string printed)
        {
            int index = Array.FindIndex(lines, 0, frontCount, entry => entry.Text == printed);
            return index >= 0 && raw.Count(entry => entry == printed) == 1
                && lines.Take(frontCount).Count(entry => entry.Text == printed) == 1
                && !card.EffectLineIndexes.Contains(index) ? index : -1;
        }

        int normal = IndexOf(tap.Normal);
        int boosted = IndexOf(tap.Boosted);
        bool compatible = card.IsPermanent && !card.IsLand && card.Types.HasFlag(CardType.Artifact)
            && card.ConditionalMana == ManaCondition.None && card.SacrificeMana.Amount == 0;
        // ProducedMana merges the abilities. An unsupported or disabled double tap must
        // never turn into two unrestricted units.
        var basic = compatible && normal >= 0 ? new Mana(tap.Output.Colors, 1) : default;
        if (!definition.Enabled || !compatible || normal < 0 || boosted < 0)
        {
            if (definition.Enabled && definition.Local)
            {
                throw new InvalidDataException($"{definition.Path} restrictedMana — expected both exact tap abilities on an artifact.");
            }
            return card with { PermanentMana = basic };
        }
        lines[normal] = lines[normal] with { Status = GoldfishLineStatus.Read };
        lines[boosted] = lines[boosted] with { Status = GoldfishLineStatus.Read };
        return card with
        {
            Lines = lines,
            PermanentMana = basic,
            RestrictedSpellMana = tap.Output,
            IsModelled = true,
            SimulationNote = definition.Note,
        };
    }
}
