using Xunit;

namespace DeckFlow.Studio.Tests.Infrastructure;

/// <summary>
/// Serializes the Published page bUnit tests.
/// </summary>
// Why: Their WaitForAssertion chains time out under full-suite parallel load (Published_UnpublishConfirmationAndRestore_UpdateBothViews observed 2026-12-18). DisableParallelization runs the collection alone after the parallel tests.
[CollectionDefinition("PublishedPageSerial", DisableParallelization = true)]
public sealed class PublishedPageCollection
{
}
