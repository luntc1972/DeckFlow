using System.Globalization;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

[Flags]
internal enum GoldfishTemporaryKeyword
{
    None = 0,
    Trample = 1,
    DoubleStrike = 2,
    Haste = 4,
    Hexproof = 8,
    Indestructible = 16,
}

internal sealed record GoldfishCreatureGrant(bool LegendaryOnly, int Bonus, GoldfishTemporaryKeyword Keywords);

internal sealed record GoldfishAttackTransform(
    string[] Front, int FrontPower, int FrontToughness, string[] Back, int BackPower, int BackToughness, Cost Cost,
    GoldfishCreatureGrant? Grant, bool ReturnAtUpkeep)
{
    internal static bool TryReadBackKeywords(string line, out (bool Vigilance, bool Trample) keywords)
    {
        keywords = line.Equals("Vigilance, trample", StringComparison.Ordinal)
            ? (true, true)
            : (line.Equals("Vigilance", StringComparison.Ordinal), line.Equals("Trample", StringComparison.Ordinal));
        return keywords.Vigilance || keywords.Trample;
    }

    internal GoldfishCard? BackFace { get; init; }

    internal bool SameFaces(GoldfishAttackTransform other) =>
        Front.SequenceEqual(other.Front) && Back.SequenceEqual(other.Back) && FrontPower == other.FrontPower
        && FrontToughness == other.FrontToughness && BackPower == other.BackPower && BackToughness == other.BackToughness
        && Grant == other.Grant && ReturnAtUpkeep == other.ReturnAtUpkeep;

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
        TryReadBackKeywords(Back[0], out var keywords);
        // Build only the printed back face. The permanent retains its own identity and original face.
        var transformed = new GoldfishCard
        {
            Name = back.Name!,
            ManaValue = card.ManaValue,
            CreatureColors = card.CreatureColors,
            PermanentColors = card.PermanentColors,
            IsLegendary = true,
            IsCreature = true,
            IsPermanent = true,
            IsModelled = true,
            Types = CardType.Creature,
            Power = BackPower,
            Toughness = BackToughness,
            CreatureSubtypes = types,
            Subtypes = types,
            HasVigilance = keywords.Vigilance,
            TrampleCharge = keywords.Trample ? 0 : null,
            IsEvasive = keywords.Trample,
            Lines = Array.AsReadOnly(lines[Front.Length..]),
            OracleText = string.Join("\n", Back),
        };
        return card with { Lines = Array.AsReadOnly(lines), AttackTransform = this with { BackFace = transformed } };
    }
}
