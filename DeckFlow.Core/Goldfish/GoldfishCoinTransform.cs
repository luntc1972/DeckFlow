using System.Globalization;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using ManaColor = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;

namespace DeckFlow.Core.Goldfish;

internal enum GoldfishFlipAction { DamageSelf, GainLife, ReturnTransformed }

internal sealed record GoldfishFlipOutcome(GoldfishFlipAction Kind, int Count = 0)
{
    internal string Description => Kind switch
    {
        GoldfishFlipAction.DamageSelf => $"take {Count} damage",
        GoldfishFlipAction.GainLife => $"gain {Count} life",
        _ => "return transformed",
    };
}

internal sealed record GoldfishCoinFlip(Trigger When, bool OwnTurnOnly, GoldfishFlipOutcome Lose, GoldfishFlipOutcome Win,
    Trigger BonusFor, int BonusCount);

/// <summary>A cast-triggered coin flip with a transformed planeswalker return.</summary>
internal sealed record GoldfishCoinTransform(string Line, string Entry, GoldfishCoinFlip Flip, int Loyalty,
    ManaColor Colors, GoldfishLoyaltyMode[] Modes)
{
    internal bool Matches(GoldfishCoinTransform other) =>
        Line == other.Line && Entry == other.Entry && Flip == other.Flip && Loyalty == other.Loyalty && Colors == other.Colors
        && Modes.All(m => other.Modes.Any(next => m.Line == next.Line));

    internal GoldfishCard? Bind(ScryfallCardData raw, GoldfishCard card)
    {
        if (raw.Layout is not (null or "transform") || raw.CardFaces is not [var front, var back] || !card.IsCreature || !card.IsLegendary
            || card.Name != $"{front.Name} // {back.Name}" || front.OracleText is null || back.OracleText is null
            || front.TypeLine?.StartsWith("Legendary Creature", StringComparison.Ordinal) != true
            || back.TypeLine?.StartsWith("Legendary Planeswalker", StringComparison.Ordinal) != true
            || (back.Loyalty is not null && back.Loyalty != Loyalty.ToString(CultureInfo.InvariantCulture)))
        {
            return null;
        }

        string[] first = front.OracleText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string[] second = back.OracleText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // Older snapshots spell out each face name and use the longer entry wording.
        string frontName = front.Name!;
        string backName = back.Name!;
        string shortFront = GoldfishOracle.ShortName(frontName);
        for (int i = 0; i < first.Length; i++)
        {
            first[i] = first[i].Replace(frontName, shortFront, StringComparison.Ordinal);
        }
        if (second.Length > 0)
        {
            second[0] = second[0].Replace(backName, GoldfishOracle.ShortName(backName), StringComparison.Ordinal)
                .Replace(" enters the battlefield ", " enters ", StringComparison.Ordinal);
        }
        int trigger = Array.IndexOf(first, Line);
        var lines = card.Lines.ToArray();
        if (trigger < 0 || Array.LastIndexOf(first, Line) != trigger || card.EffectLineIndexes.Contains(trigger)
            || second.Length == 0 || second[0] != Entry || lines.Length != first.Length + second.Length)
        {
            return null;
        }

        lines[trigger] = lines[trigger] with { Status = GoldfishLineStatus.Read };
        lines[first.Length] = lines[first.Length] with { Status = GoldfishLineStatus.Read };
        var choices = new List<GoldfishLoyaltyMode>();
        foreach (var mode in Modes)
        {
            int[] indexes = Enumerable.Range(1, second.Length - 1)
                .Where(i => GoldfishLoyaltyMode.Normalize(second[i]) == mode.Line).ToArray();
            if (indexes is not [int index])
            {
                return null;
            }
            choices.Add(mode with { LineIndex = index });
            var status = mode.Kind == GoldfishLoyaltyMode.Action.DamageThenDrawIfColor
                ? GoldfishLineStatus.PartlyRead : GoldfishLineStatus.Read;
            lines[first.Length + index] = lines[first.Length + index] with { Status = status };
        }

        var walker = new GoldfishCard
        {
            Name = back.Name!,
            ManaValue = card.ManaValue,
            IsLegendary = true,
            IsPlaneswalker = true,
            IsPermanent = true,
            IsModelled = true,
            StartingLoyalty = Loyalty,
            PermanentColors = Colors,
            Subtypes = back.TypeLine.Split('—').Skip(1).SelectMany(text => text.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray(),
            LoyaltyModes = choices.AsReadOnly(),
            Lines = Array.AsReadOnly(lines[first.Length..]),
            OracleText = back.OracleText,
        };
        return card with
        {
            ReturnedPlaneswalker = walker,
            Lines = Array.AsReadOnly(lines),
            Effects = [.. card.Effects, new Effect(EffectKind.CoinTransform, Flip.When, 1) { CoinFlip = Flip }],
            EffectLineIndexes = [.. card.EffectLineIndexes, trigger],
        };
    }
}
