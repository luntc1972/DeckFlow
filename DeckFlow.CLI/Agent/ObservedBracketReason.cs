using DeckFlow.Core.Commander;

namespace DeckFlow.CLI.Agent;

/// <summary>A Commander bracket constraint reason with catalog card names.</summary>
/// <param name="Code">Constraint that produced the reason.</param>
/// <param name="AffectedCards">Affected card names in the run catalog.</param>
/// <param name="Count">Number of cards or combinations counted by the constraint.</param>
/// <param name="Limit">Limit applied by the constraint.</param>
/// <param name="Category">Game Changer category, when applicable.</param>
/// <param name="OmittedNames">Number of affected card names absent from the run catalog.</param>
public sealed record ObservedBracketReason(
    CommanderConstraintCode Code,
    IReadOnlyList<string> AffectedCards,
    int Count,
    int Limit,
    CommanderGameChangerCategory? Category,
    int OmittedNames);
