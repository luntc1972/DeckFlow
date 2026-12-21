namespace DeckFlow.Core.Knowledge.Discovery;

/// <summary>Indicates invalid card discovery input.</summary>
public sealed class CardDiscoveryInputException : Exception
{
    /// <summary>Creates an exception describing the invalid input.</summary>
    public CardDiscoveryInputException(string message) : base(message)
    {
    }
}
