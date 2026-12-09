namespace DeckFlow.CLI.CategoryKnowledgeApi;

/// <summary>
/// Thrown when the remote category knowledge API cannot answer a read.
/// </summary>
public sealed class CategoryKnowledgeUnavailableException : Exception
{
    /// <summary>
    /// Creates the exception with its reason and a key-free message.
    /// </summary>
    /// <param name="reason">Classified failure reason.</param>
    /// <param name="message">Description that never contains the key.</param>
    /// <param name="innerException">Underlying failure, if any.</param>
    public CategoryKnowledgeUnavailableException(CategoryKnowledgeUnavailableReason reason, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Reason = reason;
    }

    /// <summary>Classified failure reason.</summary>
    public CategoryKnowledgeUnavailableReason Reason { get; }
}
