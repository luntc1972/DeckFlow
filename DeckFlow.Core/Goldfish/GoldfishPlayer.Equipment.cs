using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal sealed partial class Permanent
    {
        private List<Permanent>? _equippedBy;

        internal Permanent? EquippedCreature { get; private set; }
        private bool AnimatesWithCounters { get; set; }
        internal bool AnimatedByCounterEquipment => _equippedBy?.Exists(static gear => gear.AnimatesWithCounters) == true;
        internal bool HasProtectiveEquipment => _equippedBy?.Exists(static gear => !gear.AnimatesWithCounters) == true
            && Creature && !Removed;
        internal bool HasEquipmentShroud => HasProtectiveEquipment
            && _equippedBy!.Exists(source => source.Card.Effects.Any(effect => effect.Kind == EffectKind.EquippedHasteShroud));

        internal IReadOnlyList<Permanent> AttachedEquipment => _equippedBy is null ? [] : _equippedBy;

        private void CheckAttachments()
        {
            if ((EquippedCreature is not null && Creature) || (_equippedBy is { Count: > 0 } && !Creature))
            {
                DetachEquipment();
            }
        }

        internal void AttachTo(Permanent target, bool animateWithCounters = false)
        {
            DetachEquipment();
            AnimatesWithCounters = animateWithCounters;
            EquippedCreature = target;
            (target._equippedBy ??= []).Add(this);
        }

        // Track battlefield objects, never card IDs. A returned creature is a new object.
        private void DetachEquipment()
        {
            if (EquippedCreature is { } target)
            {
                target._equippedBy!.Remove(this);
                EquippedCreature = null;
                target.CheckAttachments();
            }
            if (_equippedBy is { Count: > 0 })
            {
                foreach (var source in _equippedBy)
                {
                    source.EquippedCreature = null;
                }
                _equippedBy.Clear();
            }
        }
    }

    internal bool TryEquip(Permanent source, Cost cost, Cost? reserve)
    {
        var seat = Driver as TableGame.Seat;
        var stack = seat?.Game.StackPilot;
        if ((stack is not null && !stack.PrepareActivation(seat!))
            || source.Removed || source.Creature || !Board.Contains(source))
        {
            return false;
        }

        // Rank the current wearer too, even if it now has shroud. Moving away and
        // back solely because the grant made it untargetable is a free equip loop.
        var target = Board.Where(p => p.Creature && !p.Removed
                && (p == source.EquippedCreature || (!p.HasProtectiveEquipment && GoldfishCounterEngineCards.CanTargetForCounter(source, p))))
            .OrderByDescending(p => p.Entered).ThenByDescending(p => p.Power).FirstOrDefault();
        if (target is null || target == source.EquippedCreature)
        {
            return false;
        }
        return stack is not null
            ? stack.ActivateEquip(seat!, source, target, cost, reserve)
            : Mana.Pay(cost, reserve: reserve) && ResolveEquip(source, target);
    }

    internal bool ResolveEquip(Permanent source, Permanent target)
    {
        if (target.Removed || !target.Creature || !Board.Contains(target)
            || !GoldfishCounterEngineCards.CanTargetForCounter(source, target))
        {
            return false;
        }
        if (!source.Removed && !source.Creature && Board.Contains(source))
        {
            source.AttachTo(target);
        }
        return true;
    }
}
