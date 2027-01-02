using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal enum SpellResponseEffect { ProtectPlayerAndPermanents, OpponentsCannotCast, TargetPlayerDiscards }

/// <summary>Validated printed instructions with an independent choice of gift or discard policy.</summary>
internal sealed record GoldfishSpellResponse(SpellResponseEffect Effect, string Line, int Count = 0,
    bool Promise = false, bool PreferSelfForDescend = false)
{
    internal bool Gift => Effect == SpellResponseEffect.ProtectPlayerAndPermanents;
    internal bool TargetsPlayer => Effect == SpellResponseEffect.TargetPlayerDiscards;

    internal bool Matches(GoldfishCard card, int frontCount, string raw)
    {
        const string Reminder = "Gift a card (You may promise an opponent a gift as you cast this spell. If you do, they draw a card before its other effects.)";
        if (!card.IsInstantOrSorcerySpell || card.CastingCost.HasX)
        {
            return false;
        }

        var lines = raw.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return frontCount == lines.Length && (Gift
            ? lines is ["Gift a card" or Reminder, var giftEffect] && giftEffect == Line
            : lines is [var effect] && effect == Line);
    }

    internal bool SameInstructions(GoldfishSpellResponse? other) =>
        other is not null && other.Effect == Effect && other.Line == Line && other.Count == Count;
}
