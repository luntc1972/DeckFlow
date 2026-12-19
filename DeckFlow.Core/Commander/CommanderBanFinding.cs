namespace DeckFlow.Core.Commander;

/// <summary>A banned card found during Commander deck assessment.</summary>
/// <param name="CardName">The banned card's submitted name.</param>
/// <param name="Source">The source of the ban.</param>
/// <param name="Placement">The placement where the card was found.</param>
public sealed record CommanderBanFinding(string CardName, CommanderBanSource Source, CommanderCardPlacement Placement);
