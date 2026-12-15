namespace DeckFlow.Core.Content;

/// <summary>The operation would remove the deck builder's last account.</summary>
public sealed class LastAccountException : InvalidOperationException
{
    /// <summary>Initializes the exception with the creator profile error message.</summary>
    public LastAccountException()
        : base("A deck builder needs at least one account.")
    {
    }
}
