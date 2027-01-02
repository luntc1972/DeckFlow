namespace DeckFlow.Core.Goldfish;

/// <summary>One reward per living opponent meeting the printed threshold this turn.</summary>
internal sealed record GoldfishEndStepReward(bool Draw, bool WatchDraws, int Minimum)
{
    internal string Instruction
    {
        get
        {
            string action = Draw ? "draw a card" : "create a Treasure token";
            string threshold = Minimum switch
            {
                2 => "two",
                3 => "three",
                4 => "four",
                5 => "five",
                6 => "six",
                7 => "seven",
                8 => "eight",
                9 => "nine",
                10 => "ten",
                _ => Minimum.ToString(System.Globalization.CultureInfo.InvariantCulture),
            };
            string condition = WatchDraws ? $"drew {threshold} or more cards this turn"
                : $"had {threshold} or more lands enter the battlefield under their control this turn";
            return $"{action} for each opponent who {condition}";
        }
    }
}

internal sealed partial class GoldfishPlayer
{
    private int _landsEnteredThisTurn;
    internal bool WatchesEachEndStep => _models.HasEachEndStep;

    internal void ResolveEndStepRewards(IReadOnlyList<GoldfishEndStepReward> rewards)
    {
        if (Driver is not TableGame.Seat owner)
        {
            return;
        }
        foreach (var reward in rewards)
        {
            int count = 0;
            foreach (var seat in owner.Game.Seats)
            {
                if (seat != owner && seat.Loss is null
                    && (reward.WatchDraws ? seat.Player._cardsDrawn : seat.Player._landsEnteredThisTurn) >= reward.Minimum)
                {
                    count++;
                }
            }
            if (count == 0)
            {
                continue;
            }
            if (reward.Draw)
            {
                Draw(count);
            }
            else
            {
                MakeTokens(GoldfishTokenType.Treasure, count);
            }
            if (Driver.Finished)
            {
                return;
            }
        }
    }
}
