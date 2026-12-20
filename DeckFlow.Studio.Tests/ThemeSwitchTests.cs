using Bunit;
using DeckFlow.Studio.Shared;
using Microsoft.JSInterop;

namespace DeckFlow.Studio.Tests;

/// <summary>Exercises the sidebar theme controls and their browser interop.</summary>
public sealed class ThemeSwitchTests : BunitContext
{
    /// <summary>The expanded group reads the current theme and applies a new choice.</summary>
    [Fact]
    public void Expanded_ReflectsBrowserThemeAndAppliesDark()
    {
        JSInterop.Setup<string>("studioTheme.get").SetResult("light");
        var change = JSInterop.SetupVoid("studioTheme.set", "dark");
        change.SetVoidResult();
        var cut = Render<ThemeSwitch>();

        Assert.Equal(new[] { "Light", "Dark" },
            cut.FindAll("[role='group'][aria-label='Theme'] button").Select(button => button.TextContent.Trim()));
        Assert.Equal("Light", cut.Find("button[aria-pressed='true']").TextContent.Trim());

        cut.FindAll("button")[1].Click();

        Assert.Equal("dark", Assert.Single(Assert.Single(change.Invocations).Arguments));
        Assert.Equal("Dark", cut.Find("button[aria-pressed='true']").TextContent.Trim());
    }

    /// <summary>The rail exposes the current and next themes and toggles between Light and Dark.</summary>
    [Fact]
    public void Collapsed_TogglesLightDarkLight()
    {
        JSInterop.Setup<string>("studioTheme.get").SetResult("light");
        var change = JSInterop.SetupVoid("studioTheme.set", _ => true);
        change.SetVoidResult();
        var cut = Render<ThemeSwitch>(parameters => parameters.Add(component => component.Collapsed, true));

        var labels = new[]
        {
            "Theme: Light. Switch to Dark",
            "Theme: Dark. Switch to Light"
        };

        foreach (var label in labels)
        {
            var button = Assert.Single(cut.FindAll("button"));
            Assert.Equal(label, button.GetAttribute("aria-label"));
            Assert.Equal(label, button.GetAttribute("title"));
            button.Click();
        }

        Assert.Equal(labels[0], cut.Find("button").GetAttribute("aria-label"));
        Assert.Equal(new[] { "dark", "light" },
            change.Invocations.Select(invocation => Assert.IsType<string>(Assert.Single(invocation.Arguments))));
    }

    /// <summary>Failed reads and writes leave a usable control with a consistent pressed state.</summary>
    /// <param name="disposed">Whether the initial interop read fails during disposal.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InteropFailure_LeavesControlUsable(bool disposed)
    {
        JSInterop.Setup<string>("studioTheme.get").SetException(disposed
            ? new ObjectDisposedException(nameof(ThemeSwitch))
            : new InvalidOperationException("Prerendering"));
        var rejectDark = true;
        JSInterop.SetupVoid("studioTheme.set", _ => rejectDark).SetException(new JSDisconnectedException("Disconnected"));
        var cut = Render<ThemeSwitch>();

        Assert.Equal("Light", cut.Find("button[aria-pressed='true']").TextContent.Trim());

        cut.FindAll("button")[1].Click();

        Assert.Equal("Light", cut.Find("button[aria-pressed='true']").TextContent.Trim());

        rejectDark = false;
        JSInterop.SetupVoid("studioTheme.set", "dark").SetVoidResult();
        cut.FindAll("button")[1].Click();

        Assert.Equal("Dark", cut.Find("button[aria-pressed='true']").TextContent.Trim());
    }
}
