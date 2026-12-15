namespace DeckFlow.Core.Commander;

/// <summary>The decision returned by the Commander ban resolver.</summary>
public enum CommanderBanStatus
{
    /// <summary>The card is banned.</summary>
    Banned,

    /// <summary>The card is legal despite the upstream ban status.</summary>
    Legal,

    /// <summary>The caller should apply its existing interpretation of the upstream status.</summary>
    Defer,
}
