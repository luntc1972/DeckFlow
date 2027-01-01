using Xunit;

namespace DeckFlow.Studio.Tests.Infrastructure;

/// <summary>
/// Keeps tests that set the process-wide Windows error mode from running
/// alongside other tests.
/// </summary>
// Why: The intermittent failure occurred only in full parallel runs, and the other writer was not identified.
[CollectionDefinition("ProcessErrorModeSerial", DisableParallelization = true)]
public sealed class ProcessErrorModeCollection
{
}
