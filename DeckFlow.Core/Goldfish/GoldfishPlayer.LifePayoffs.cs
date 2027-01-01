using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private int _lastLandForLifeTurn = -1;

    private void QueueDeathReturn(Permanent source)
    {
        if (!Graveyard.Contains(source.Id))
        {
            return;
        }

        for (int index = 0; index < source.Card.Effects.Count; index++)
        {
            var effect = source.Card.Effects[index];
            if (effect is not { Trigger: Trigger.DiesAsCreature, Kind: EffectKind.ReturnAsEnchantment } || !source.IsActive(effect))
            {
                continue;
            }
            _graveyardVersions ??= new int[_cards.Count];
            int version = _graveyardVersions[source.Id];
            if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } })
            {
                _triggers!.Enqueue(this, source, index, null, version);
            }
            else
            {
                // The immediate scheduler resolves this before a simultaneous graveyard shuffle.
                ReturnAsEnchantment(source, version);
            }
        }
    }

    internal void ReturnAsEnchantment(Permanent source, int version)
    {
        if (!IsCurrentGraveyardTarget(new GraveyardTarget(source.Id, version)) || !TakeFromGraveyard(source.Id))
        {
            return;
        }

        var card = Card(source.Id) with
        {
            IsCreature = false,
            Types = CardType.Enchantment,
            Power = 0,
            Toughness = null,
            CreatureSubtypes = [],
            Subtypes = [],
        };
        var enchantment = new Permanent(card, source.Id, Driver.Turn, false, false, 0);
        Board.Add(enchantment);
        EnterCardModels(enchantment);
        QueuePermanentEntries(enchantment);
    }
}
