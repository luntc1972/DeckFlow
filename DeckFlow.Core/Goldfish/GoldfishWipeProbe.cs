using static DeckFlow.Core.Goldfish.GoldfishStatistics;
using PlayerAnswer = DeckFlow.Core.Goldfish.GoldfishCard.Answer;

namespace DeckFlow.Core.Goldfish;

/// <summary>Measures recovery after a simulated board wipe.</summary>
internal sealed class GoldfishWipeProbe(int wipeTurn, bool forceWipe = false)
{
    private int _powerBeforeWipe;

    internal bool HitCheckpoint { get; private set; }
    internal bool NoCreatures { get; private set; }
    internal bool StoppedWipe { get; private set; }
    internal int CreaturesDestroyed { get; private set; }
    internal int HandAfterWipe { get; private set; }
    internal int? TurnsToRegainPower { get; private set; }

    /// <summary>Checks the player’s battlefield after the turn for the wipe experiment.</summary>
    internal void AfterPlayerTurn(GoldfishPlayer player, int turn, Outcome outcome)
    {
        if (turn == wipeTurn && outcome == Outcome.None)
        {
            HitCheckpoint = true;
            NoCreatures = player.CreatureCount == 0;
            if (forceWipe && !NoCreatures)
            {
                _powerBeforeWipe = CreaturePower(player);
                StoppedWipe = player.Protect(PlayerAnswer.Counterspell | PlayerAnswer.Destroy);
                if (!StoppedWipe)
                {
                    CreaturesDestroyed = player.SweepCreatures();
                }

                player.Mana.ClearFloating();
            }

            HandAfterWipe = player.Hand.Count;
        }
        else if (turn > wipeTurn && CreaturesDestroyed > 0 && TurnsToRegainPower is null
            && (outcome == Outcome.None || IsWin(outcome)) && player.CreatureCount > 0
            && CreaturePower(player) >= _powerBeforeWipe)
        {
            TurnsToRegainPower = turn - wipeTurn;
        }
    }

    /// <summary>Totals the power of the player’s current creatures.</summary>
    private static int CreaturePower(GoldfishPlayer player) =>
        player.Board.Where(permanent => permanent.Creature).Sum(permanent => GoldfishEffects.Power(player, permanent));
}
