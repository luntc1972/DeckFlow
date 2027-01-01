using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private List<Permanent>? _phased;

    /// <summary>Set aside an object and its attached equipment without leaving the battlefield.</summary>
    internal void PhaseOut(Permanent source)
    {
        if (!Board.Remove(source))
        {
            return;
        }
        (_phased ??= []).Add(source);
        if (source.AttachedAura is { } aura)
        {
            PhaseOut(aura);
        }
        foreach (var gear in source.AttachedEquipment)
        {
            PhaseOut(gear);
        }
    }

    internal bool IsPhasedOut(Permanent permanent) => _phased?.Contains(permanent) == true;

    internal void PhaseOutAll()
    {
        (_phased ??= []).AddRange(Board);
        Board.Clear();
    }

    internal void PhaseIn()
    {
        if (_phased is { Count: > 0 })
        {
            Board.AddRange(_phased);
            _phased.Clear();
        }
    }

    internal bool CanPhaseAlly(Permanent source, Permanent target) =>
        target.Creature && !target.Removed && Board.Contains(target)
        && GoldfishCounterEngineCards.CanTargetControlledCreature(this, source, target);

    internal Permanent? ChoosePhaseAlly(Permanent source, Effect effect)
    {
        if (effect.PhaseFirstEligible)
        {
            return Board.Find(p => p != source && CanPhaseAlly(source, p));
        }
        if (Driver is TableGame.Seat { Game.StackPilot: { } pilot } seat)
        {
            return pilot.ThreatenedAlly(seat, source);
        }
        return null;
    }
}
