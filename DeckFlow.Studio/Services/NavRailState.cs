namespace DeckFlow.Studio.Services;

/// <summary>Remembers the owner's navigation rail choice for the current Studio circuit.</summary>
public sealed class NavRailState
{
    // Why: A full reload starts a new circuit and restores the route defaults.
    /// <summary>Gets the owner's choice, or null until the first toggle.</summary>
    public bool? ExplicitChoice { get; private set; }

    /// <summary>Occurs when the owner toggles the rail.</summary>
    public event Action? Changed;

    /// <summary>Returns the effective collapsed state for a base-relative route.</summary>
    public bool IsCollapsed(string route)
    {
        return ExplicitChoice ?? string.Equals(
            route.Split('?', '#')[0].Trim('/'), "agent-workbench", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Stores the opposite of the effective state and notifies listeners.</summary>
    public void Toggle(string route)
    {
        ExplicitChoice = !IsCollapsed(route);
        Changed?.Invoke();
    }
}
