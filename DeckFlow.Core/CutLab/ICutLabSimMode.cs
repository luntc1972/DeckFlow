namespace DeckFlow.Core.CutLab;

/// <summary>Provides the simulator's feature mode for the current request.</summary>
public interface ICutLabSimMode
{
    /// <summary>Whether the simulator uses the final roles from Cut Lab analysis.</summary>
    bool FinalRolesOn { get; }
}
