using System.Globalization;
using ScryfallCardData = DeckFlow.Core.Manabase.ScryfallCardData;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>A creature that transforms on the battlefield without changing objects.</summary>
internal sealed record GoldfishCounterTransform(string ManaLine, string CastLine, GoldfishPrintedAbility BackAbility, ManaColor ManaColors,
    ManaColor BackColors, int MinimumManaSpent, int Count, int TransformAt)
{
    internal GoldfishCard? Bind(ScryfallCardData raw, GoldfishCard card)
    {
        if (raw.Layout != "transform" || raw.CardFaces is not [var front, var back] || !card.IsCreature || !card.IsLegendary
            || card.Name != $"{front.Name} // {back.Name}" || front.OracleText is null || back.OracleText != BackAbility.Line
            || front.TypeLine?.StartsWith("Legendary Creature — ", StringComparison.Ordinal) != true
            || back.TypeLine?.StartsWith("Legendary Creature — ", StringComparison.Ordinal) != true
            || !int.TryParse(back.Power, NumberStyles.None, CultureInfo.InvariantCulture, out int power)
            || !int.TryParse(back.Toughness, NumberStyles.None, CultureInfo.InvariantCulture, out int toughness)
            || power > 100 || toughness is < 1 or > 100
            || front.OracleText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                is not [var mana, var cast] || mana != ManaLine || cast != CastLine || card.Lines.Count != 3)
        {
            return null;
        }

        var lines = card.Lines.Select(line => line with { Status = GoldfishLineStatus.Read }).ToArray();
        var subtypes = back.TypeLine.Split('—')[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var reverse = new GoldfishCard
        {
            Name = back.Name!,
            ManaValue = card.ManaValue,
            IsPermanent = true,
            IsLegendary = true,
            IsCreature = true,
            Types = CardType.Creature,
            Power = power,
            Toughness = toughness,
            CreatureSubtypes = subtypes,
            Subtypes = subtypes,
            PermanentColors = BackColors,
            Lines = Array.AsReadOnly(lines[2..]),
            OracleText = BackAbility.Line,
            IsModelled = true,
            PrintedAbilitiesBound = true,
            Effects = [BackAbility.Effect],
            EffectLineIndexes = [0],
        };
        return card with
        {
            CounterTransformFace = reverse,
            PermanentMana = new Mana(ManaColors, 1),
            ConditionalMana = ManaCondition.NoncreatureSpell,
            Lines = Array.AsReadOnly(lines),
            IsModelled = true,
            Effects = [new Effect(EffectKind.CounterTransform, Trigger.NoncreatureCast, Count)
            {
                MinimumManaSpent = MinimumManaSpent,
                TransformAt = TransformAt,
            }],
            EffectLineIndexes = [1],
        };
    }
}
