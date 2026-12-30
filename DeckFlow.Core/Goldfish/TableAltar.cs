namespace DeckFlow.Core.Goldfish;

internal sealed partial class TableGame
{
    private void MillAltarOpponents(Seat caster, int count)
    {
        // A battlefield replacement can alter milling regardless of which player controls it.
        if (Seats.Any(seat => seat.Loss is null && seat.Player.Board.Any(piece =>
            !piece.Removed && UnresolvedMill.IsMatch(piece.Card.OracleText))))
        {
            return;
        }

        foreach (Seat opponent in Seats)
        {
            if (opponent == caster || opponent.Loss is not null)
            {
                continue;
            }

            GoldfishPlayer player = opponent.Player;
            ReadOnlySpan<int> library = player.Library;
            int safe = 0;
            while (safe < count && safe < library.Length
                && !UnresolvedMill.IsMatch(player.Card(library[^(safe + 1)]).OracleText))
            {
                safe++;
            }

            if (safe > 0)
            {
                player.MillFromTop(safe);
            }
        }
    }
}
