using DeckFlow.Studio.Services;

namespace DeckFlow.Studio.Tests;

/// <summary>Verifies the theme cookie allowlist and default.</summary>
public sealed class StudioThemeTests
{
    [Fact]
    public void FormControlStyles_Disabled_UseThemeSurfaceAndTextColors()
    {
        var css = AgentWorkbenchPolishTests.ReadStudioCss("wwwroot", "css", "studio-theme.css");

        Assert.Matches(@"\.form-control:disabled\s*\{[^}]*\bbackground-color:\s*var\(--studio-bg\);[^}]*\bcolor:\s*var\(--studio-muted\);", css);
        Assert.Matches(@"\.form-control:disabled::placeholder\s*\{[^}]*\bcolor:\s*var\(--studio-muted\);[^}]*\bopacity:\s*1;", css);
    }

    [Fact]
    public void NavigationMenuIcon_ThemeChanges_UsesThemeTextColor()
    {
        var css = AgentWorkbenchPolishTests.ReadStudioCss("Shared", "NavMenu.razor.css");

        Assert.Matches(@"\.navbar-toggler-icon\s*\{[^}]*\bcolor:\s*var\(--studio-text\);", css);
        Assert.Matches(@"\.navbar-toggler-icon::after\s*\{[^}]*\bborder-block-start:\s*2px solid currentColor;", css);
    }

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
