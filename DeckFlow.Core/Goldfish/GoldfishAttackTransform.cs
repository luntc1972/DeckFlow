using System.Globalization;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed record GoldfishAttackTransform(
    string[] Front, int FrontPower, int FrontToughness, string[] Back, int BackPower, int BackToughness, Cost Cost, int Bonus)
{
    internal GoldfishCard? BackFace { get; init; }

    internal bool SameFaces(GoldfishAttackTransform other) =>
        Front.SequenceEqual(other.Front) && Back.SequenceEqual(other.Back) && FrontPower == other.FrontPower
        && FrontToughness == other.FrontToughness && BackPower == other.BackPower && BackToughness == other.BackToughness;

    internal GoldfishCard? Bind(ScryfallCardData raw, GoldfishCard card)
    {
        const string LegendaryCreature = "Legendary Creature — ";
        if (raw.Layout is not (null or "transform") || raw.CardFaces is not [var front, var back] || !card.IsLegendary || !card.IsCreature
            || card.Name != $"{front.Name} // {back.Name}" || card.Lines.Count != Front.Length + Back.Length
            || front.TypeLine?.StartsWith(LegendaryCreature, StringComparison.Ordinal) != true
            || back.TypeLine?.StartsWith(LegendaryCreature, StringComparison.Ordinal) != true
            || front.Power != FrontPower.ToString(CultureInfo.InvariantCulture) || front.Toughness != FrontToughness.ToString(CultureInfo.InvariantCulture)
            || back.Power != BackPower.ToString(CultureInfo.InvariantCulture) || back.Toughness != BackToughness.ToString(CultureInfo.InvariantCulture)
            || front.OracleText?.Trim().ReplaceLineEndings("\n") != string.Join("\n", Front)
            || back.OracleText?.Trim().ReplaceLineEndings("\n") != string.Join("\n", Back))
        {
            return null;
        }
        var lines = card.Lines.ToArray();
        for (int i = Front.Length - 1; i < lines.Length; i++)
        {
            lines[i] = lines[i] with { Status = GoldfishLineStatus.Read };
        }
        string[] types = back.TypeLine[LegendaryCreature.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool trample = Back[0].Contains("trample", StringComparison.OrdinalIgnoreCase);
        var transformed = card with
        {
            Name = back.Name!,
            Power = BackPower,
            Toughness = BackToughness,
            CreatureSubtypes = types,
            Subtypes = types,
            HasVigilance = Back[0].Contains("Vigilance", StringComparison.Ordinal),
            TrampleCharge = trample ? 0 : null,
            IsEvasive = trample,
            LandsToBattlefield = 0,
            LandsToHand = 0,
            Search = null,
            Effects = [],
            EffectLineIndexes = [],
            EntryTriggerLines = [],
            Rules = [],
            Lines = Array.AsReadOnly(lines[Front.Length..]),
            OracleText = string.Join("\n", Back),
        };
        return card with { Lines = Array.AsReadOnly(lines), AttackTransform = this with { BackFace = transformed } };
    }
}
