namespace DeckFlow.Core.Goldfish;

internal enum GoldfishEndStepEvent { CreatureCounter, PlaneswalkerEntry }

/// <summary>Checks a turn event or counts live counters without counting artifact creatures twice.</summary>
internal sealed record GoldfishEndStepDamage(int MinimumCounters = 0, GoldfishEndStepEvent? Event = null)
{
    internal bool MeetsCondition(GoldfishPlayer owner)
    {
        if (Event is not null)
        {
            return Event == GoldfishEndStepEvent.CreatureCounter ? owner.PutCounterOnCreature : owner.PlaneswalkerEntered;
        }
        long total = 0;
        foreach (var permanent in owner.Board)
        {
            if (!permanent.Removed && (permanent.Artifact || permanent.Creature))
            {
                total += permanent.CounterCount;
                if (total >= MinimumCounters)
                {
                    return true;
                }
            }
        }
        return false;
    }
}
