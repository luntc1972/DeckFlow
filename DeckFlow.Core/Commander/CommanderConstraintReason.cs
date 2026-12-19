namespace DeckFlow.Core.Commander;

/// <summary>A confirmed reason that a deck exceeds a Commander tier constraint.</summary>
/// <param name="Code">The stable identifier for the constraint.</param>
/// <param name="AffectedCards">The cards involved in the reason, when known.</param>
/// <param name="Count">The measured count of cards, combo pairs, or declared plans.</param>
/// <param name="Limit">The maximum count the tier allows for this constraint.</param>
/// <param name="Category">The Game Changer category for a category cap reason.</param>
public sealed record CommanderConstraintReason(
    CommanderConstraintCode Code,
    IReadOnlyList<string> AffectedCards,
    int Count,
    int Limit,
    CommanderGameChangerCategory? Category = null);
