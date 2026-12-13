namespace DeckFlow.CLI.Agent;

/// <summary>Scorable Cut Lab roles assigned to a catalog card.</summary>
/// <param name="CardName">Canonical card name.</param>
/// <param name="Roles">Scorable role keys.</param>
public sealed record ObservedCutLabRole(
    string CardName,
    IReadOnlyList<string> Roles);
