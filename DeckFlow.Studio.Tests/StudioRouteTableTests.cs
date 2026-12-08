using System.Reflection;
using DeckFlow.Studio.Pages;
using Microsoft.AspNetCore.Components;

namespace DeckFlow.Studio.Tests;

/// <summary>Guards against accidentally restoring removed production-sync routes.</summary>
public sealed class StudioRouteTableTests
{
    [Fact]
    public void RemovedProdSyncRoutes_AreNotRegistered()
    {
        var routes = typeof(Publish).Assembly.GetTypes()
            .SelectMany(type => type.GetCustomAttributes<RouteAttribute>())
            .Select(attribute => attribute.Template)
            .ToArray();

        Assert.Contains("/publish", routes, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("/direct-push", routes, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("/pull-from-prod", routes, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("/reconcile", routes, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("/data-coverage", routes, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("/git-body-coverage", routes, StringComparer.OrdinalIgnoreCase);
    }
}
