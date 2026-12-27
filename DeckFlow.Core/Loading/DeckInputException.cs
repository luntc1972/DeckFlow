namespace DeckFlow.Core.Loading;

/// <summary>Indicates that a submitted deck input is invalid.</summary>
public sealed class DeckInputException : InvalidOperationException
{
    /// <summary>Creates an exception with a message describing the invalid input.</summary>
    public DeckInputException(string message) : base(message)
    {
    }
}
