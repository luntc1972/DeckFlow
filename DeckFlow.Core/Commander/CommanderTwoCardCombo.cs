namespace DeckFlow.Core.Commander;

/// <summary>A confirmed combo involving two named cards.</summary>
/// <param name="FirstCard">The first card in the combo.</param>
/// <param name="SecondCard">The second card in the combo.</param>
public sealed record CommanderTwoCardCombo(string FirstCard, string SecondCard);
