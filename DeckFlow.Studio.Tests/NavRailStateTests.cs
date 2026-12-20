using DeckFlow.Studio.Services;

namespace DeckFlow.Studio.Tests;

/// <summary>Verifies the navigation rail's circuit state.</summary>
public sealed class NavRailStateTests
{
    /// <summary>Checks the route default before any owner choice.</summary>
    [Theory]
    [InlineData("/agent-workbench", true)]
    [InlineData("/agent-workbench?run=x", true)]
    [InlineData("/", false)]
    [InlineData("/guide", false)]
    public void IsCollapsed_UsesRouteDefault(string route, bool expected)
    {
        Assert.Equal(expected, new NavRailState().IsCollapsed(route));
    }

    /// <summary>Checks that both explicit choices override every route default.</summary>
    [Theory]
    [InlineData("/", false)]
    [InlineData("/guide", false)]
    [InlineData("/agent-workbench", true)]
    [InlineData("/agent-workbench?run=x", true)]
    public void Toggle_StoresChoiceAcrossRoutes(string route, bool defaultCollapsed)
    {
        var state = new NavRailState();

        state.Toggle(route);

        Assert.Equal(!defaultCollapsed, state.IsCollapsed("/"));
        Assert.Equal(!defaultCollapsed, state.IsCollapsed("/agent-workbench?run=x"));
    }

    /// <summary>Checks that each toggle notifies listeners once.</summary>
    [Fact]
    public void Toggle_RaisesChangedOncePerClick()
    {
        var state = new NavRailState();
        var notifications = 0;
        state.Changed += () => notifications++;

        state.Toggle("/");
        Assert.Equal(1, notifications);

        state.Toggle("/agent-workbench");
        Assert.Equal(2, notifications);
        Assert.False(state.IsCollapsed("/agent-workbench"));
    }
}
