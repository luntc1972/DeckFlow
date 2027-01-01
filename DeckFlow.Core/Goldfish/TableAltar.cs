namespace DeckFlow.Core.Goldfish;

/// <summary>Implements ordinary Altar of the Brood milling in the table simulation.</summary>
internal sealed partial class TableGame
{
    // Ordinary milling can resolve a modeled shuffle. The combo shortcut must still
    // decline when it cannot guarantee that an opponent's library will stay empty.
    private static bool BlocksOrdinaryMill(GoldfishCard card)
    {
        if (!UnresolvedMill.IsMatch(card.OracleText))
        {
            return false;
        }
        if (!card.PrintedAbilitiesBound || !card.ShufflesGraveyard)
        {
            return true;
        }

        foreach (string line in card.OracleText.Split('\n', StringSplitOptions.TrimEntries))
        {
            if (!UnresolvedMill.IsMatch(line))
            {
                continue;
            }

            bool covered = false;
            for (int i = 0; i < card.EffectLineIndexes.Count; i++)
            {
                if (card.Effects[i].Kind == GoldfishCard.EffectKind.ShuffleGraveyard
                    && card.Lines[card.EffectLineIndexes[i]].Text == GoldfishCardProfiler.RuleLine(line))
                {
                    covered = true;
                    break;
                }
            }
            if (!covered)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Mills each living opponent up to the requested count or the first unresolved graveyard effect.</summary>
    private void MillAltarOpponents(Seat caster, int count)
    {
        // A battlefield replacement can alter milling regardless of which player controls it.
        if (Seats.Any(seat => seat.Loss is null && seat.Player.Board.Any(piece =>
            !piece.Removed && BlocksOrdinaryMill(piece.Card))))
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
                && !BlocksOrdinaryMill(player.Card(library[^(safe + 1)])))
            {
                safe++;
            }

            if (safe > 0)
            {
                player.MillFromTop(safe, caster.Player.StackAltarCombo ? caster.Position : null);
            }
        }
    }
}
