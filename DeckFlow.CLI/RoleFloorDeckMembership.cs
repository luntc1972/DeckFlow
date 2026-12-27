namespace DeckFlow.CLI;

/// <summary>Holds the mainboard and commander card names for one deck.</summary>
internal sealed record RoleFloorDeckMembership(IReadOnlyCollection<string> Mainboard, IReadOnlyCollection<string> Commanders);
