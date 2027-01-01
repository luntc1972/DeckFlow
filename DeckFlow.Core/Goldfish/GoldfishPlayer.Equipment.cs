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
        internal int CounterEquipmentCount => _equippedBy?.Count(static gear => gear.AnimatesWithCounters) ?? 0;
        private int CounterEquipmentBonus
        {
            get
            {
                int count = CounterEquipmentCount;
                return count == 0 ? 0 : (int)Math.Min(CounterCount * count, int.MaxValue);
            }
        }
        internal bool LeavesWithWearer { get; set; }
        internal bool Planeswalker => Card.IsPlaneswalker && !AnimatedByCounterEquipment;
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

        if (source.Card.Effects.FirstOrDefault(e => e.Kind == EffectKind.EquipPlaneswalker)?.ActivationCost is { } walkerCost)
        {
            if (source.EquippedCreature is not null)
            {
                return false;
            }
            bool Eligible(Permanent p) => !p.Removed && p != source && GoldfishCounterEngineCards.CanTargetForCounter(source, p);
            var walker = Board.Find(p => p.Planeswalker && p.LoyaltyCounters > 0 && Eligible(p));
            var wearer = walker ?? Board.Where(p => p.Creature && p.CounterCount > 0 && Eligible(p))
                .OrderByDescending(p => p.CounterCount).FirstOrDefault();
            return wearer is not null && PayEquip(source, wearer, walker is null ? cost : walkerCost, reserve, walker is not null);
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
        return PayEquip(source, target, cost, reserve, planeswalker: false);
    }

    private bool PayEquip(Permanent source, Permanent target, Cost cost, Cost? reserve, bool planeswalker) =>
        Driver is TableGame.Seat { Game.StackPilot: { } stack } seat
            ? stack.ActivateEquip(seat, source, target, cost, reserve, planeswalker)
            : Mana.Pay(cost, reserve: reserve) && ResolveEquip(source, target, planeswalker);

    internal bool ResolveEquip(Permanent source, Permanent target, bool planeswalker)
    {
        if (target.Removed || !(planeswalker ? target.Planeswalker : target.Creature) || !Board.Contains(target)
            || !GoldfishCounterEngineCards.CanTargetForCounter(source, target))
        {
            return false;
        }
        if (!source.Removed && !source.Creature && Board.Contains(source))
        {
            source.AttachTo(target, animateWithCounters: source.Card.Effects.Any(e => e.Kind == EffectKind.EquippedCreature));
        }
        return true;
    }
}
