namespace DeckFlow.Core.Content;

/// <summary>The account already belongs to the deck builder.</summary>
public sealed class AccountAlreadyExistsException : InvalidOperationException
{
    /// <summary>Initializes the exception with the creator profile error message.</summary>
    public AccountAlreadyExistsException()
        : base("Account already on this builder.")
    {
    }
}
