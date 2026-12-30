namespace DeckFlow.CLI.Agent;

/// <summary>Cut Lab findings for a stored deck.</summary>
/// <param name="CardCount">Number of cards analyzed.</param>
/// <param name="MainboardCount">Number of mainboard cards.</param>
/// <param name="IsLegal">Whether Cut Lab found the deck legal.</param>
/// <param name="BannedCardsPresent">Catalog names of banned cards present.</param>
/// <param name="CommanderSelectionRequired">Whether Cut Lab requires an explicit commander selection.</param>
/// <param name="CommanderChoices">Eligible commander names from the catalog.</param>
/// <param name="CardRoles">Scorable role keys assigned to each card.</param>
/// <param name="ComboDataAvailable">Whether combo data was available.</param>
/// <param name="CategoryDataAvailable">Whether category data was available.</param>
/// <param name="FindingCount">Number of structural findings.</param>
/// <param name="CurrentActualLands">Land count of the simulated working list.</param>
/// <param name="CurrentTargetLands">Land target of the simulated working list.</param>
/// <param name="Rulings">Outcome of reading and applying the run deck's saved rulings, if named.</param>
public sealed record ObservedCutLab(
    int CardCount,
    int MainboardCount,
    bool IsLegal,
    IReadOnlyList<string> BannedCardsPresent,
    bool CommanderSelectionRequired,
    IReadOnlyList<string> CommanderChoices,
    IReadOnlyList<ObservedCutLabRole> CardRoles,
    bool ComboDataAvailable,
    bool CategoryDataAvailable,
    int FindingCount,
    int? CurrentActualLands,
    double? CurrentTargetLands,
    ObservedCutLabRulings? Rulings);
