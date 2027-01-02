namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal bool TrySelectPlayerTarget(GoldfishCard card, int id, out int? target)
    {
        if (card.SpellResponse is { } response)
        {
            return SelectResponsePlayer(response, id, out target);
        }
        target = null;
        if (card.Storm is not { ChooseNewTargets: true })
        {
            return true;
        }

        target = Driver.ChooseDamageTarget();
        // Choosing our own seat would spend a drain without advancing the plan.
        return target.HasValue && (Driver is not TableGame.Seat caster || target != caster.Position);
    }

    internal bool LegalPlayerTarget(GoldfishCard card, int? target) =>
        card.SpellResponse is { TargetsPlayer: true } ? LegalResponsePlayer(target)
        : card.Storm is not { ChooseNewTargets: true } || (target is int position && Driver switch
        {
            TableGame.Seat owner => owner.Game.CanTargetPlayer(owner, owner.Game.Seats[position]),
            GoldfishGame solo => solo.Rivals[position].Alive,
            _ => false,
        });

    private void ResolvePlayerLifeChange(GoldfishCard card, int? target)
    {
        if (card.Storm is { ChooseNewTargets: true } rule && target is int position && LegalPlayerTarget(card, position))
        {
            // Apply the two life changes together, including when the controller targeted themselves.
            Driver.DealDamageAndGainLife(position, rule.Loss, rule.Gain);
            ResolveTriggers();
        }
    }

    // Assign all copies together on trigger resolution. A later response can invalidate any
    // of those targets, but the next copy must not silently select a replacement.
    internal int[]? ChooseStormTargets(GoldfishCard card, int? original, int count, bool originalPending)
    {
        if (count == 0 || original is not int first || card.Storm is not { ChooseNewTargets: true } storm)
        {
            return null;
        }

        var table = Driver as TableGame.Seat;
        var solo = Driver as GoldfishGame;
        int seats = table?.Game.Seats.Length ?? solo!.Rivals.Length;
        var life = new double[seats];
        for (int i = 0; i < seats; i++)
        {
            if (table?.Position != i && LegalPlayerTarget(card, i))
            {
                life[i] = table is null ? solo!.Rivals[i].Life : table.Game.Seats[i].Life;
            }
        }
        if (originalPending)
        {
            life[first] -= storm.Loss;
        }

        var chosen = new int[count];
        for (int i = 0; i < count; i++)
        {
            int next = -1;
            for (int j = 0; j < seats; j++)
            {
                if (life[j] > 0 && (next < 0 || life[j] < life[next]))
                {
                    next = j;
                }
            }
            // Storm permits retaining the original target even when it has become illegal.
            if (next < 0)
            {
                next = first;
            }
            chosen[i] = next;
            life[next] -= storm.Loss;
        }
        return chosen;
    }
}
