namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal sealed partial class Permanent
    {
        internal GraveyardTarget? EnchantedCard { get; set; }
        internal Permanent? EnchantedCreature { get; set; }
        internal Permanent? AttachedAura { get; set; }
        private int AuraPenalty => AttachedAura?.Card.Reanimation?.ReducePower ?? 0;
    }

    // The pilot chooses from its own graveyard. A creature that leaves and returns is a new object.
    internal GraveyardTarget? ChooseReanimationTarget()
    {
        int id = Graveyard.Where(i => Card(i).IsCreature).OrderByDescending(i => Card(i).ManaValue).FirstOrDefault(-1);
        if (id < 0)
        {
            return null;
        }
        _graveyardVersions ??= new int[_cards.Count];
        return new(id, _graveyardVersions[id]);
    }

    internal bool PrepareReanimation(GoldfishCard spell, ref GraveyardTarget? target)
    {
        if (spell.Reanimation is null)
        {
            return true;
        }
        target ??= ChooseReanimationTarget();
        return LegalReanimationTarget(spell, target);
    }

    internal bool LegalReanimationTarget(GoldfishCard spell, GraveyardTarget? target) =>
        spell.Reanimation is null || target is not null && IsCurrentGraveyardTarget(target) && Card(target.CardId).IsCreature;

    private void ResolveReanimation(GoldfishReanimation rule, Permanent? source, GraveyardTarget target, int entryCount)
    {
        if (rule.IsAura && source is not null)
        {
            if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } pilot })
            {
                for (int i = 0; i < entryCount; i++)
                {
                    pilot.CaptureReanimation(this, source);
                }
            }
            else
            {
                ReturnEnchantedCard(source);
            }
            return;
        }

        if (!rule.IsAura && IsCurrentGraveyardTarget(target) && TakeFromGraveyard(target.CardId))
        {
            // Legacy entry triggers must wait until the life loss has finished.
            using var deferred = _triggers!.DeferUntilRuleCompletes();
            ResolvePlacement(target.CardId, queueEntryEffects: true);
            if (rule.LoseLife)
            {
                Driver.ChangeLife(-Card(target.CardId).ManaValue, checkForLoss: true);
            }
        }
    }

    internal void ReturnEnchantedCard(Permanent aura)
    {
        if (aura.Removed || !Board.Contains(aura) || aura.EnchantedCard is not { } target)
        {
            return;
        }
        if (!IsCurrentGraveyardTarget(target) || !TakeFromGraveyard(target.CardId))
        {
            PutInGraveyard(aura);
            return;
        }
        ResolvePlacement(target.CardId, attachedAura: aura);
    }

    internal bool RemoveUnattachedAuras()
    {
        if (_models.HasReanimation)
        {
            foreach (var aura in Board)
            {
                if (aura.EnchantedCard is { } card && !IsCurrentGraveyardTarget(card))
                {
                    PutInGraveyard(aura);
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>Prevent departing attachments and wearers from sending each other to a second zone mid-batch.</summary>
    internal void DetachDepartingPairs(IReadOnlyList<Permanent> leaving)
    {
        if (leaving.Count < 2)
        {
            return;
        }
        foreach (var aura in leaving)
        {
            // Equipment leaves in the same event as its wearer. No zero-loyalty check occurs between them.
            if (aura.EquippedCreature is { } wearer && leaving.Contains(wearer))
            {
                aura.LeavesWithWearer = true;
            }
            if (!_models.HasReanimation || aura.EnchantedCreature is not { } host || !leaving.Contains(host))
            {
                continue;
            }
            aura.EnchantedCreature = null;
            host.AttachedAura = null;
            // The trigger still goes on the stack. It cannot sacrifice a host that has left.
            if (aura.Card.Reanimation is { SacrificeOnLeave: true }
                && Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } pilot })
            {
                pilot.CaptureReanimation(this, aura, host);
            }
        }
    }

    private void DetachReanimation(Permanent departing)
    {
        if (departing.AttachedAura is { } aura)
        {
            departing.AttachedAura = null;
            aura.EnchantedCreature = null;
            if (!aura.Removed && Board.Contains(aura))
            {
                PutInGraveyard(aura);
            }
        }
        if (departing.EnchantedCreature is not { } creature)
        {
            return;
        }
        departing.EnchantedCreature = null;
        creature.AttachedAura = null;
        if (departing.Card.Reanimation is { SacrificeOnLeave: true })
        {
            if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } pilot })
            {
                pilot.CaptureReanimation(this, departing, creature);
            }
            else
            {
                SacrificeEnchantedCreature(creature);
            }
        }
    }

    internal void SacrificeEnchantedCreature(Permanent creature)
    {
        if (!creature.Removed && Board.Contains(creature))
        {
            Remove(creature);
        }
    }
}
