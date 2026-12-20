namespace DeckFlow.Studio.Services;

/// <summary>Defines the Studio theme preferences accepted from the browser.</summary>
public static class StudioTheme
{
    /// <summary>The cookie that stores the Studio theme preference.</summary>
    public const string CookieName = "studio-theme";

    /// <summary>Always use the light palette.</summary>
    public const string Light = "light";

    /// <summary>Always use the dark palette.</summary>
    public const string Dark = "dark";

    /// <summary>Accepts a supported theme and defaults to Light for every other value.</summary>
    public static string Resolve(string? cookieValue) => cookieValue switch
    {
        Dark => Dark,
        _ => Light
    };
}
