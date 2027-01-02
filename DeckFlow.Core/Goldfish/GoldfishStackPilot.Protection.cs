using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;
using Seat = DeckFlow.Core.Goldfish.TableGame.Seat;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishStackPilot
{
    private bool TryProtectCore(Seat seat) =>
        UseCardModels && _stack.TryGet(_stack.TopId, out var threat)
        && ThreatenedCore(seat, threat) is { } target
        && (_game.TryProtectPermanent(seat, target)
            || threat.Payload.Model?.Target is { } aim && _game.TryGrantDeathReturn(seat, target, aim.Removal));

    private Permanent? ThreatenedCore(Seat owner, StackFrame<Item> threat, Func<Permanent, bool>? accept = null)
    {
        if (threat.Controller == owner.Position || threat.Payload.IsAbility || owner.Loss is not null
            || owner.ProtectedUntilUntap)
        {
            return null;
        }

        var caster = _game.Seats[threat.Controller];
        if (threat.Payload.Model?.Target is { Controller: { } controller, Permanent: { } piece } target
            && controller == owner && target.Removal.Kind == TableRemoval.Kind.Targeted
            && TableGame.IsCorePermanent(owner, piece) && owner.Player.Board.Contains(piece)
            && target.Removal.Matches(owner, piece, caster) && (accept is null || accept(piece)))
        {
            return piece;
        }

        if (threat.Payload.Targeted is { } spell)
        {
            foreach (var aim in spell.Chosen)
            {
                if (aim.Controller == owner && aim.Permanent is { } victim && TableGame.IsCorePermanent(owner, victim)
                    && IsLegal(caster, Spell(threat), aim) && (accept is null || accept(victim)))
                {
                    return victim;
                }
            }
        }
        return null;
    }

    private static bool CanShootCreature(Seat caster, Seat owner, Permanent target, Permanent source) =>
        owner.Loss is null && !owner.ProtectedUntilUntap && !target.Removed && owner.Player.Board.Contains(target)
        && CreatureTarget.Matches(owner, target, caster)
        && GoldfishCounterEngineCards.CanTargetFromHand(source.Card, target, opposing: true);

    private StackOutcome ResolveCreatureShot(Seat caster, Seat owner, Permanent target, Permanent source)
    {
        // A final counter can kill the source as a cost. Only the target must still be present.
        if (!CanShootCreature(caster, owner, target, source))
        {
            return StackOutcome.AllTargetsIllegal;
        }

        // Use the combat damage ledger so state-based actions see prior damage and cleanup clears both.
        MarkDamage(target, 1);
        return StackOutcome.Resolved;
    }
}
