namespace DeckFlow.Core.CutLab;

/// <summary>Serializable user-adjusted turn goals for the three existing Cut Lab by-turn metrics.</summary>
public sealed record CutLabGoalSettings
{
    /// <summary>Target turn by which the commander should be castable.</summary>
    public int CommanderByTurn { get; init; } = CutLabGoalDefaults.CommanderByTurn;

    /// <summary>Target turn by which an engine card should be castable.</summary>
    public int EngineByTurn { get; init; } = CutLabGoalDefaults.EngineByTurn;

    /// <summary>Target turn by which a representative plan line should be castable.</summary>
    public int RepresentativeLineByTurn { get; init; } = CutLabGoalDefaults.RepresentativeLineByTurn;
}
