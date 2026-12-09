using DeckFlow.Web.Extensions;
using DeckFlow.Web.Infrastructure;
using DeckFlow.Web.Services.Analytics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DeckFlow.Web.Tests.Infrastructure;

public sealed class AnalyticsMiddlewareExclusionTests
{
    [Theory]
    [InlineData("/api/category-knowledge/processed-deck-count")]
    [InlineData("/API/Category-Knowledge/commander-rows")]
    public async Task AnalyticsMiddleware_AgentApiPath_DoesNotEnqueue(string path)
    {
        var buffer = new RequestMetricsBuffer();

        var nextCalled = await InvokeAsync(buffer, path);

        Assert.True(nextCalled);
        Assert.False(buffer.Reader.TryRead(out _));
    }

    [Theory]
    [InlineData("/api/suggestions/card")]
    [InlineData("/api/category-knowledge-other")]
    public async Task AnalyticsMiddleware_OtherApiPath_Enqueues(string path)
    {
        var buffer = new RequestMetricsBuffer();

        var nextCalled = await InvokeAsync(buffer, path);

        Assert.True(nextCalled);
        Assert.True(buffer.Reader.TryRead(out _));
    }

    private static async Task<bool> InvokeAsync(RequestMetricsBuffer buffer, string path)
    {
        var middleware = new AnalyticsMiddleware(buffer, new AnalyticsSaltAccessor(), NullLogger<AnalyticsMiddleware>.Instance);
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        var nextCalled = false;

        await middleware.InvokeAsync(context, httpContext =>
        {
            nextCalled = true;
            httpContext.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        });

        return nextCalled;
    }
}
