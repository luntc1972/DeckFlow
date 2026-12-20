using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.CutLab;

/// <summary>Stable seeded defaults and supported bounds for persisted Cut Lab turn goals.</summary>
public static class CutLabGoalDefaults
{
    /// <summary>Minimum allowed goal turn after clamping untrusted persisted values.</summary>
    public const int MinGoalTurn = 1;

    /// <summary>Maximum allowed goal turn after clamping untrusted persisted values.</summary>
    public const int MaxGoalTurn = 15;

    /// <summary>Default commander cast-turn target seeded from the calibrated explosive cap.</summary>
    public const int CommanderByTurn = CedhMulliganCalibration.TurnCapExplosive;

    /// <summary>Default engine cast-turn target seeded from the calibrated early-engine cap.</summary>
    public const int EngineByTurn = CedhMulliganCalibration.TurnCapEngine;

    /// <summary>Default representative-line target seeded from the calibrated plan-line cap.</summary>
    public const int RepresentativeLineByTurn = CedhMulliganCalibration.RepresentativeLineTurnCap;
}
