namespace DeckFlow.Core.Content;

/// <summary>The requested deck builder does not exist.</summary>
public sealed class DeckBuilderNotFoundException : InvalidOperationException
{
    /// <summary>Initializes the exception with the creator profile error message.</summary>
    public DeckBuilderNotFoundException()
        : base("Deck builder does not exist.")
    {
    }
}
