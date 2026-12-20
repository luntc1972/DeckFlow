using DeckFlow.Studio;

namespace DeckFlow.Studio.Tests;

/// <summary>Unit tests for startup bind failure detection and the operator remedy.</summary>
public sealed class StudioBindFailureDiagnosticsTests
{
    /// <summary>Verifies that the remedy names the packaged endpoint setting.</summary>
    [Fact]
    public void RemedyMessageTemplate_NamesKestrelEndpointSetting()
    {
        Assert.Contains("Kestrel__Endpoints__Http__Url=http://localhost:",
            StudioBindFailureDiagnostics.RemedyMessageTemplate);
    }

    /// <summary>Verifies that the remedy omits the overridden URLs setting.</summary>
    [Fact]
    public void RemedyMessageTemplate_OmitsAspNetCoreUrlsSetting()
    {
        Assert.DoesNotContain("ASPNETCORE_URLS", StudioBindFailureDiagnostics.RemedyMessageTemplate);
    }

    /// <summary>Verifies that the remedy retains the log directory placeholder.</summary>
    [Fact]
    public void RemedyMessageTemplate_IncludesLogDirectoryPlaceholder()
    {
        Assert.Contains("{LogDir}", StudioBindFailureDiagnostics.RemedyMessageTemplate);
    }

    /// <summary>Verifies that an occupied port is recognized as a bind failure.</summary>
    [Fact]
    public void IsBindFailure_AddressAlreadyInUse_ReturnsTrue()
    {
        var exception = new IOException("Failed to bind to address http://localhost:5271: address already in use.");

        Assert.True(StudioBindFailureDiagnostics.IsBindFailure(exception));
    }

    /// <summary>Verifies that a database lock is excluded from bind failure detection.</summary>
    [Fact]
    public void IsBindFailure_DatabaseFileLocked_ReturnsFalse()
    {
        var exception = new InvalidOperationException("Database file is locked");

        Assert.False(StudioBindFailureDiagnostics.IsBindFailure(exception));
    }
}
