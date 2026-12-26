namespace DeckFlow.Core.Goldfish;

/// <summary>A listed combo excluded from the simulation.</summary>
/// <param name="CardNames">The named pieces in the combo.</param>
/// <param name="Reason">Why the simulator excluded it.</param>
public sealed record GoldfishSkippedCombo(IReadOnlyList<string> CardNames, string Reason);
