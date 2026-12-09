namespace DeckFlow.Core.Orchestration;

/// <summary>A failed approved-body copy with its content-KB-relative artifact path.</summary>
public sealed class ContentArtifactCopyException : IOException
{
    /// <summary>Creates a copy failure retaining the underlying exception.</summary>
    public ContentArtifactCopyException(string relativeArtifactPath, Exception innerException)
        : base("Could not copy approved content artifact.", innerException)
    {
        RelativeArtifactPath = relativeArtifactPath;
    }

    /// <summary>Gets the artifact path relative to the content KB root.</summary>
    public string RelativeArtifactPath { get; }
}
