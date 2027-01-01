using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>One exact Oracle line, the required source types, and its supported effect.</summary>
internal sealed record GoldfishPrintedAbility(string Line, CardType RequiredTypes, Effect Effect, Effect? AdditionalEffect = null);
