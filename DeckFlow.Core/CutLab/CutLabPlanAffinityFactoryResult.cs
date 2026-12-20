namespace DeckFlow.Core.CutLab;

/// <summary>Contains resolved affinities and whether checked commander-theme evidence is complete.</summary>
/// <param name="Affinities">Resolved affinities, or <see langword="null"/> when no plan profile exists.</param>
/// <param name="CheckedCommanderThemesAvailable">Whether all validated checked commander-theme fetches succeeded and meet the minimum deck sample.</param>
public sealed record CutLabPlanAffinityFactoryResult(
    IReadOnlyDictionary<string, CutLabPlanAffinity>? Affinities,
    bool CheckedCommanderThemesAvailable);
