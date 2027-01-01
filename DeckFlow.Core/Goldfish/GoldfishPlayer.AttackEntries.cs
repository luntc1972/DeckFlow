namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal readonly record struct AttackEntry(Permanent Source, int AttackerIndex, GoldfishCardRule Rule);
    private List<Permanent>? _combatExiles;

    /// <summary>Only declared attackers count. Snapshot sources and active tiers before any entry changes the board.</summary>
    internal List<AttackEntry>? AttackEntries(IReadOnlyList<Permanent> declared)
    {
        if (!_models.HasAttackEntries)
        {
            return null;
        }

        List<AttackEntry>? triggers = null;
        foreach (var source in Board)
        {
            foreach (var rule in source.Card.Rules)
            {
                if (!rule.AttackEntry || source.Removed || source.Charge < rule.MinimumCharge)
                {
                    continue;
                }
                for (int i = 0; i < declared.Count; i++)
                {
                    if (rule.When == GoldfishRuleEvent.SelfAttacks
                        ? declared[i] == source
                        : !declared[i].Card.IsCreatureType(rule.Actions[0].AttackSubtype!))
                    {
                        (triggers ??= []).Add(new(source, i, rule));
                    }
                }
            }
        }
        return triggers;
    }

    internal Permanent? ResolveAttackEntry(GoldfishCardRule rule, bool canAttackChosenDefender)
    {
        var action = rule.Actions[0];
        if (action.AttackingToken is { } card)
        {
            var token = new Permanent(card, -1, Driver.Turn, false, true, card.Power, Driver.OwnTurns) { LeavesAfterCombat = true };
            int extraFood = TookFoodReplacementCount;
            Board.Add(token);
            // The delayed exile still applies if the chosen defender left before this trigger resolved.
            (_combatExiles ??= []).Add(token);
            CreatureTokenEntered(token, extraFood);
            return canAttackChosenDefender ? token : null;
        }

        return LookForAttacker(action, canAttackChosenDefender);
    }

    /// <summary>Exile follows the same object. A bounced, phased or destroyed token is no longer on this battlefield.</summary>
    internal void EndAttackEntries(GoldfishStackPilot? stack)
    {
        if (_combatExiles is not { } tokens)
        {
            return;
        }

        _combatExiles = null;
        foreach (var token in tokens)
        {
            if (!token.Removed && Board.Contains(token))
            {
                if (stack is null)
                {
                    RemoveFromBoard(token);
                }
                else
                {
                    stack.CaptureCombatExile(this, token);
                }
            }
        }
    }

    private Permanent? LookForAttacker(GoldfishRuleAction action, bool canAttackChosenDefender)
    {
        Span<int> looked = stackalloc int[Math.Min(_remaining, action.Count)];
        _library.AsSpan(_remaining - looked.Length, looked.Length).CopyTo(looked);
        int selected = -1;
        for (int index = looked.Length - 1; index >= 0; index--)
        {
            int id = looked[index];
            RecordSlotAccess(id);
            GoldfishCard card = Card(id);
            if (canAttackChosenDefender && id >= CommanderCount && card.IsCreature && card.IsCreatureType(action.AttackSubtype!)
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
