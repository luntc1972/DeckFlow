namespace DeckFlow.Core.CutLab;

/// <summary>Resolves the effective Cut Lab role floors for one request.</summary>
public interface ICutLabFloorResolver
{
    /// <summary>Returns one resolved floor row per Cut Lab role.</summary>
    IReadOnlyList<CutLabResolvedFloor> Resolve(
        CutLabState state,
        double commanderManaValue,
        IReadOnlyList<string> commanderNames);
}
