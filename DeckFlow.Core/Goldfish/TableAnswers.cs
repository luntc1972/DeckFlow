namespace DeckFlow.Core.Goldfish;

internal sealed partial class TableGame
{
    private IEnumerable<Seat> AnsweringSeats(Seat caster)
    {
        int start = Array.IndexOf(Order, _active?.Position ?? caster.Position);
        for (int offset = 0; offset < Order.Length; offset++)
        {
            Seat seat = Seats[Order[(start + offset) % Order.Length]];
            if (seat != caster && seat.Loss is null)
            {
                yield return seat;
            }
        }
    }

    private bool AnswerSpell(Seat caster, GoldfishCard spell, bool wins = false)
    {
        if (Finished || TableCounterspell.CannotBeCountered(spell)
            || (!wins && spell.ManaValue < 5))
        {
            return false;
        }

        foreach (Seat seat in AnsweringSeats(caster))
        {
            if (!wins && OpponentWithHighestThreat(seat) != caster)
            {
                continue;
            }

            GoldfishPlayer player = seat.Player;
            int index = player.Hand.FindIndex(id => TableCounterspell.Matches(player.Card(id), spell)
                && player.Mana.Pay(player.Card(id).CastingCost, effectLife: GoldfishPolicy.LifeLoss(player.Card(id))));
            if (index < 0)
            {
                continue;
            }

            caster.SpellsCountered++;
            seat.CounterspellsUsed++;
            int answer = player.Hand[index];
            player.TakeFromOrigin(answer);
            player.Resolve(answer);
            return true;
        }

        return false;
    }
}
