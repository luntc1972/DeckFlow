namespace DeckFlow.Core.Goldfish;

/// <summary>How much of a card's Oracle text the simulator reads.</summary>
public enum GoldfishCardStatus
{
    /// <summary>All lines are read, or the card has no lines.</summary>
    Full,
    /// <summary>Some instructions are read and some are unread.</summary>
    Partial,
    /// <summary>The card has lines and no instruction is read.</summary>
    None,
}
