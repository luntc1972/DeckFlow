using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Resolves Winota attack looks against the pilot's physical library and battlefield.</summary>
internal sealed partial class GoldfishPlayer
{
    private readonly bool _hasWinotaAttack;

    internal int WinotaSources => _hasWinotaAttack ? Board.Count(source =>
        !source.Removed && source.Card.Effects.Any(effect => effect.Kind == EffectKind.WinotaAttack && source.IsActive(effect))) : 0;

    /// <summary>Looks at up to six cards and may put an eligible Human onto the battlefield tapped and attacking.</summary>
    internal Permanent? ResolveWinotaLook(bool canAttackChosenDefender)
    {
        Span<int> looked = stackalloc int[Math.Min(_remaining, 6)];
        _library.AsSpan(_remaining - looked.Length, looked.Length).CopyTo(looked);
        int selected = -1;
        for (int index = looked.Length - 1; index >= 0; index--)
        {
            int id = looked[index];
            RecordSlotAccess(id);
            GoldfishCard card = Card(id);
            if (canAttackChosenDefender && id >= CommanderCount && card.IsCreature && GoldfishWinota.IsHuman(card)
                && (selected < 0 || card.Power > Card(looked[selected]).Power))
            {
                selected = index;
            }
        }

        Span<int> bottom = stackalloc int[looked.Length - (selected < 0 ? 0 : 1)];
        int rest = 0;
        for (int index = 0; index < looked.Length; index++)
        {
            if (index != selected)
            {
                bottom[rest++] = looked[index];
            }
        }

        // Finish moving the looked-at batch before the entrant's abilities can touch the library.
        _remaining -= looked.Length;
        if (bottom.Length > 0)
        {
            _shuffle.Shuffle(bottom);
            Array.Copy(_library, 0, _library, bottom.Length, _remaining);
            bottom.CopyTo(_library);
            _remaining += bottom.Length;
        }

        return selected < 0 ? null : ResolvePlacement(looked[selected], entersTapped: true, indestructible: true);
    }
}
