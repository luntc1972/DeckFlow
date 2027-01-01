namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    // X belongs to the additional cost, so casting without paying the mana cost still chooses X.
    internal int ChooseSweepX(int id)
    {
        if (Card(id).VariableSweep is not { } rule)
        {
            return 0;
        }
        if (rule.Cost == GoldfishVariableCost.DiscardCards)
        {
            return Math.Min(rule.MaxX, Hand.Count - (Hand.Contains(id) ? 1 : 0));
        }
        // The policy leaves one life. If the life total cannot change, only X = 0 is payable.
        return Driver is TableGame.Seat { ProtectedUntilUntap: true }
            ? 0 : (int)Math.Clamp(Driver.Life - 1, 0, rule.MaxX);
    }

    private void PaySweepCost(GoldfishCard card, int x)
    {
        if (x == 0)
        {
            return;
        }
        if (card.VariableSweep is not { } rule || x < 0 || x > rule.MaxX)
        {
            throw new InvalidOperationException("Invalid additional casting cost.");
        }
        if (rule.Cost == GoldfishVariableCost.DiscardCards)
        {
            if (Hand.Count < x)
            {
                throw new InvalidOperationException("Insufficient cards for the announced discard.");
            }
            DiscardCards(x);
            return;
        }
        if (Driver.Life < x || Driver is TableGame.Seat { ProtectedUntilUntap: true })
        {
            throw new InvalidOperationException("Cannot pay the announced life cost.");
        }
        Driver.ChangeLife(-x, checkForLoss: true);
    }

    internal void ResolveVariableSweep(GoldfishCard spell, int x)
    {
        if (x == 0)
        {
            return;
        }
        bool damage = spell.VariableSweep!.Effect == GoldfishSweepEffect.DamageEachCreatureAndPlayer;
        if (Driver is TableGame.Seat caster)
        {
            caster.Game.ResolveVariableSweep(caster, spell, damage, x);
            return;
        }

        var dying = ApplyCreatureSweep(spell, damage, x, null);
        if (damage)
        {
            Driver.DrainOpponents(false, x, null);
            Driver.DamageSelf(x);
        }
        if (dying is not null)
        {
            RemoveCreatures(dying);
        }
        if (Driver is GoldfishGame game && !Driver.Finished && x >= spell.VariableSweep!.MaxX)
        {
            game.SweepRivals();
        }
    }

    // The stack pilot checks state-based actions once the whole spell has resolved.
    internal List<Permanent>? ApplyCreatureSweep(GoldfishCard spell, bool damage, int x, GoldfishStackPilot? stack)
    {
        List<Permanent>? dying = null;
        foreach (var creature in Board)
        {
            if (!creature.Creature || creature.Removed)
            {
                continue;
            }
            if (!damage)
            {
                creature.TemporaryPower -= x;
                creature.TemporaryToughness -= x;
            }
            else if (!GoldfishCounterEngineCards.CanReceiveSpellDamage(this, spell, creature))
            {
                continue;
            }
            else if (stack is null)
            {
                creature.LegacyDamage += x;
            }
            else
            {
                stack.MarkDamage(creature, x);
            }

            // The pilot uses this snapshot only for sweeper statistics.
            int marked = stack?.MarkedDamage(creature) ?? creature.LegacyDamage;
            if (TableCombat.HasLethalDamage(this, creature, marked))
            {
                (dying ??= []).Add(creature);
            }
        }
        return dying;
    }
}
