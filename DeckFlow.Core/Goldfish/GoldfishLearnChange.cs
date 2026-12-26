namespace DeckFlow.Core.Goldfish;

/// <summary>A choice that changed during fresh games.</summary>
/// <param name="From">Today's choice.</param>
/// <param name="To">The learned choice.</param>
/// <param name="TurnBand">When the change was made.</param>
/// <param name="Threat">The threat at the time of the change.</param>
/// <param name="Count">How often the change occurred.</param>
public sealed record GoldfishLearnChange(string From, string To, string TurnBand, string Threat, int Count);
