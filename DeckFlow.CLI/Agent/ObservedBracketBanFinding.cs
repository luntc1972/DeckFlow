using DeckFlow.Core.Commander;

namespace DeckFlow.CLI.Agent;

/// <summary>A Commander ban finding with a catalog card name.</summary>
/// <param name="CardName">Card name in the run catalog.</param>
/// <param name="Source">Source of the ban.</param>
/// <param name="Placement">Placement of the card in the assessed deck.</param>
public sealed record ObservedBracketBanFinding(string CardName, CommanderBanSource Source, CommanderCardPlacement Placement);
