using DeckFlow.Studio.Services;

namespace DeckFlow.Studio.Tests;

/// <summary>Verifies the theme cookie allowlist and default.</summary>
public sealed class StudioThemeTests
{
    /// <summary>Only exact supported cookie values select a theme.</summary>
    [Theory]
    [InlineData(null, "light")]
    [InlineData("", "light")]
    [InlineData("sepia", "light")]
    [InlineData("dArK", "light")]
    [InlineData("light", "light")]
    [InlineData("dark", "dark")]
    [InlineData("system", "light")]
    public void Resolve_ReturnsSupportedThemeOrLight(string? cookie, string expected)
    {
        Assert.Equal(expected, StudioTheme.Resolve(cookie));
    }
}
