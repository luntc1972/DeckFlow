namespace DeckFlow.Core.CutLab;

/// <summary>Supplies the feature decisions the Cut Lab analyzer uses during a run.</summary>
public interface ICutLabAnalysisFeatures
{
    /// <summary>Gets whether commander-aware role floors are enabled.</summary>
    bool CommanderFloorsEnabled { get; }

    /// <summary>Reads both structural-finding gates from the same configuration snapshot.</summary>
    (bool TwinsEnabled, bool ProvenEquivalenceEnabled) ReadFindingFlags();
}
