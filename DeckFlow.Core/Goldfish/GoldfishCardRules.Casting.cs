using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

public sealed partial class GoldfishCardRules
{
    private static GoldfishCard BindCastingChoice(GoldfishCard card, GoldfishCardRuleReader.Definition definition,
        GoldfishCardSpellMode mode, string frontOracle, ScryfallCardData? printed)
    {
        if (mode.Action == GoldfishSpellAction.GrantDeathReturn)
        {
            // The life loss depends on this instruction's target surviving until resolution.
            card = card with { Effects = [], EffectLineIndexes = [] };
        }
        bool split = mode.FaceCost is not null;
        bool matches = split
            ? printed is { Layout: "split", CardFaces: [var first, var second] }
                && first.TypeLine == "Sorcery" && second.TypeLine == "Sorcery" && second.ManaCost == mode.FaceCost
                && first.OracleText == mode.Lines[0] && second.OracleText == mode.Lines[1]
            : frontOracle.Trim().ReplaceLineEndings("\n") == string.Join('\n', mode.Lines);
        if (!definition.Enabled || !matches || card.Types != mode.Type || !card.IsInstantOrSorcerySpell
            || GoldfishRuleOwnership.HasExclusiveModel(card)
            || mode.Action == GoldfishSpellAction.DamageAndGainLife && printed?.ManaCost != mode.VariableCost)
        {
            if (definition.Local && definition.Enabled)
            {
                throw new InvalidDataException($"{definition.Path} spellMode — expected matching printed spell type, text and cost.");
            }
            // A disabled or stale mandatory cost must never leave a generic, cost-free library search.
            return card with
            {
                IsModelled = false,
                Search = null,
                SpellMode = null,
                TableInteraction = default,
                IsTargetedRemoval = false,
                Lines = card.Lines.Select(line => line with { Status = GoldfishLineStatus.Unread }).ToArray(),
            };
        }
        var cost = mode.FaceCost is { } face ? GoldfishCostParser.Parse(face) : card.CastingCost;
        if (mode.Action == GoldfishSpellAction.DamageAndGainLife)
        {
            cost = cost with { HasX = false, IsPayable = true, Generic = mode.Amount };
        }
        var lines = card.Lines.ToArray();
        for (int i = 0; i < lines.Length; i++)
        {
            lines[i] = lines[i] with
            {
                Status = split && i == 0 ? GoldfishLineStatus.Unread
                    : i == 0 && !mode.SacrificeCreature ? GoldfishLineStatus.PartlyRead : GoldfishLineStatus.Read,
            };
        }
        return card with
        {
            SpellMode = mode,
            IsModelled = true,
            CastingCost = cost,
            Search = mode.Action == GoldfishSpellAction.SearchToHand ? new Tutor(CardType.None, null, Destination.Hand) : null,
            Lines = Array.AsReadOnly(lines),
            SimulationNote = definition.Note,
            IsTargetedRemoval = false,
            IsSweeper = false,
            TableInteraction = default,
        };
    }
}
