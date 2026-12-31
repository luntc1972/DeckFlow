using ScryfallCardData = DeckFlow.Core.Manabase.ScryfallCardData;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Profiles and resolves the modeled transformation of Ral, Monsoon Mage.</summary>
internal static class GoldfishRal
{
    private const string Front = "Ral, Monsoon Mage";
    private const string Back = "Ral, Leyline Prodigy";
    private const string Flip = "Whenever you cast an instant or sorcery spell during your turn, flip a coin. If you lose the flip, Ral deals 1 damage to you. "
        + "If you win the flip, you may exile Ral. If you do, return him to the battlefield transformed under his owner's control.";
    private const string Entry = "Ral enters with an additional loyalty counter on him for each instant and sorcery spell you've cast this turn.";

    /// <summary>Recognizes Ral's cast-triggered coin flip and verifies the supported back-face entry rule.</summary>
    internal static bool Read(ScryfallCardData raw, string[] lines, ref IReadOnlyList<Effect> effects,
        ref IReadOnlyList<int> effectLines, Dictionary<int, List<(int Start, int End)>> reads)
    {
        if (raw.Layout is not (null or "transform") || raw.CardFaces is not [var front, var back]
            || front.Name != Front || back.Name != Back
            || back.OracleText is null || !back.OracleText.Split('\n').Any(IsLoyaltyEntry))
        {
            return false;
        }

        int index = Array.FindIndex(lines, line => line.Replace(Front, "Ral", StringComparison.Ordinal) == Flip);
        if (index < 0)
        {
            return false;
        }

        effects = [.. effects, new Effect(EffectKind.RalCoinFlip, Trigger.InstantOrSorceryCast, 1)];
        effectLines = [.. effectLines, index];
        reads[index] = [(0, lines[index].Length)];
        return true;
    }

    /// <summary>Builds the modeled planeswalker face used after Ral transforms.</summary>
    internal static GoldfishCard BackFace(ScryfallCardData raw, GoldfishCard front) => front with
    {
        Name = Back,
        IsCreature = false,
        IsPlaneswalker = true,
        Types = CardType.None,
        Power = 0,
        Toughness = null,
        StartingLoyalty = 2,
        CreatureColors = ManaColor.Blue | ManaColor.Red,
        CreatureSubtypes = [],
        Effects = [],
        EffectLineIndexes = [],
        OracleText = raw.CardFaces![1].OracleText!,
    };

    /// <summary>Marks Ral's supported planeswalker entry rule as read.</summary>
    internal static GoldfishOracleLine ReadLoyaltyLine(GoldfishOracleLine line) =>
        IsLoyaltyEntry(line.Text) ? line with { Status = GoldfishLineStatus.Read } : line;

    /// <summary>Recognizes the back-face rule that adds loyalty for spells cast this turn.</summary>
    private static bool IsLoyaltyEntry(string text) => text.Trim().Replace(Back, "Ral", StringComparison.Ordinal)
        .Replace(" enters the battlefield ", " enters ", StringComparison.Ordinal) == Entry;
}

/// <summary>Resolves Ral's native transformation for the controlling player.</summary>
internal sealed partial class GoldfishPlayer
{
    private int _ralInstantSorceryCasts;

    /// <summary>Checks whether Ral's cast trigger flips a coin.</summary>
    private bool CanFlipRal => _inOwnTurn;

    /// <summary>Resolves the coin flip and updates Ral's battlefield state on transformation.</summary>
    internal void ResolveRalFlip(Permanent source)
    {
        if (!CanFlipRal)
        {
            return;
        }

        if (!(_script?.CoinFlip?.Invoke() ?? (PolicyRandom.Next(2) == 0)))
        {
            Driver.DamageSelf(1);
            return;
        }

        if (source.Removed || source.Id < 0 || Card(source.Id).RalBackFace is not { } back || !Board.Remove(source))
        {
            return;
        }

        // The old battlefield object keeps its face for pending triggers. The same physical card returns with a fresh state.
        source.Removed = true;
        var returned = new Permanent(back, source.Id, Driver.Turn, false, false, 0, Driver.OwnTurns)
        {
            LoyaltyCounters = (back.StartingLoyalty ?? 0) + _ralInstantSorceryCasts,
        };
        Board.Add(returned);
        RecordEndStepEntry(returned);
        if (QueueAltarEntries(returned))
        {
            ResolveTriggers();
        }

        CommanderEnteredOrAttacked(returned);
    }
}
