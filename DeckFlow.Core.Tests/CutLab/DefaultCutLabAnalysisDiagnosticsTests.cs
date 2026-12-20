using DeckFlow.Core.CutLab;

namespace DeckFlow.Core.Tests.CutLab;

/// <summary>Tests the host-neutral default Cut Lab diagnostics.</summary>
public sealed class DefaultCutLabAnalysisDiagnosticsTests
{
    /// <summary>Verifies provider-specific exception text never reaches the user-facing message.</summary>
    [Fact]
    public void DescribeLookupFailure_ExceptionWithProviderDetails_ReturnsStableMessage()
    {
        var exception = new HttpRequestException("Connection refused (api.scryfall.com:443)");

        var message = DefaultCutLabAnalysisDiagnostics.Instance.DescribeLookupFailure(exception);

        Assert.Equal("Scryfall could not be reached right now. Try again shortly.", message);
    }
}
