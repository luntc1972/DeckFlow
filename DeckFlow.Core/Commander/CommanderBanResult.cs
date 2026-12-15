namespace DeckFlow.Core.Commander;

/// <summary>The result of resolving a card's Commander ban status.</summary>
public sealed class CommanderBanResult
{
    internal CommanderBanResult(CommanderBanStatus status, CommanderBanSource? source = null)
    {
        Status = status;
        Source = source;
    }

    /// <summary>Gets the resolver's decision.</summary>
    public CommanderBanStatus Status { get; }

    /// <summary>Gets the source of a ban, or null for a legal or deferred decision.</summary>
    public CommanderBanSource? Source { get; }
}
