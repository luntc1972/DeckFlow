namespace DeckFlow.Core.Goldfish;

/// <summary>Defines shared game limits and reproducible random streams for a pod.</summary>
internal static class PodRules
{
    // Assumptions unless a source is identified.
    internal const int TurnLimit = 20;
    internal const int StartingLife = 40;
    internal const int CommanderDamage = 21;
    internal const int LethalPoison = 10;
    internal const int CommanderTax = 2;
    internal const int RivalLibrarySize = 99;
    internal const int Rivals = 3;

    internal const int HandSize = 7;
    internal const int MinimumHand = 5;
    internal const int EarliestSweeperTurn = 4;
    internal const double NormalRemovalChance = .25;
    internal const double AheadRemovalChance = .50;
    internal const double LittleRemovalChance = .05;
    internal const double AnswerUsedElsewhereChance = .25;
    internal const double ComboRemovalChance = .35;
    internal const double BoardProtectionMultiplier = .5;
    internal const double LowSpellCounterChance = .10;
    // EDHREC Thunderbowl.
    internal const double MediumSpellCounterChance = .30;
    internal const double HighSpellCounterChance = .50;
    // Playgroup.
    internal const double SweeperChance = .10;
    internal const double TwoCreatureSweeperMultiplier = 1.3;
    internal const double ThreeCreatureSweeperMultiplier = 2.5;
    // Thunderbowl.
    internal const double GroundAttackFailure = .40;
    internal const double EvasiveAttackFailure = .20;
    internal const double AttackerDeath = .10;
    internal const double AheadPressureMultiplier = 1.5;
    internal const double WideBoardPressureMultiplier = .7;

    internal const int DeckStream = 0;
    internal const int PolicyStream = 1;
    internal const int FirstRivalStream = 2;
    internal const int LineupStream = 5;
    internal const int ChoiceStream = 6;
    internal const int ApproximationStream = 7;
    internal const int TableOrderStream = 16;
    internal const int FirstTableDeckStream = 17;
    internal const int FirstTableApproximationStream = 25;
    internal const int TablePlacementStream = 29;

    /// <summary>Creates the random stream for the specified part of a game.</summary>
    internal static Random Stream(int seed, int game, int stream) => new(StreamSeed(seed, game, stream));

    /// <summary>Derives an independent seed from the game and stream identifiers.</summary>
    internal static int StreamSeed(int seed, int game, int stream)
    {
        // Avalanche the three coordinates without the process salt used by HashCode.
        unchecked
        {
            uint value = (uint)seed + (uint)game * 0x9E3779B9u + (uint)stream * 0x85EBCA6Bu;
            value = (value ^ (value >> 16)) * 0x7FEB352Du;
            value = (value ^ (value >> 15)) * 0x846CA68Bu;
            return (int)((value ^ (value >> 16)) & 0x7FFFFFFF);
        }
    }
}
