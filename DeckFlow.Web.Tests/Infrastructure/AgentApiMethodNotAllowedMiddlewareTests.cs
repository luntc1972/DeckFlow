using DeckFlow.Web.Infrastructure;
using DeckFlow.Web.Services.CategoryKnowledgeApi;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace DeckFlow.Web.Tests.Infrastructure;

public sealed class AgentApiMethodNotAllowedMiddlewareTests
{
    private const string AgentPath = "/" + CategoryKnowledgeApiRoutes.Prefix + "/" + CategoryKnowledgeApiRoutes.ProcessedDeckCount;

    [Theory]
    [InlineData("POST")]
    [InlineData("DELETE")]
    [InlineData("HEAD")]
    public async Task InvokeAsync_AgentApiPath405_RewritesTo404WithoutAllowHeader(string method)
    {
        var context = NewContext(method, AgentPath);

        await CreateMiddleware(MethodNotAllowed).InvokeAsync(context);

        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
        Assert.False(context.Response.Headers.ContainsKey("Allow"));
    }

    [Fact]
    public async Task InvokeAsync_OtherApiPath405_LeavesResponseUnchanged()
    {
        var context = NewContext("DELETE", "/api/cutlab/plan");

        await CreateMiddleware(MethodNotAllowed).InvokeAsync(context);

        Assert.Equal(StatusCodes.Status405MethodNotAllowed, context.Response.StatusCode);
        Assert.Equal("GET", context.Response.Headers.Allow.ToString());
    }

    [Theory]
    [InlineData(StatusCodes.Status200OK)]
    [InlineData(StatusCodes.Status400BadRequest)]
    [InlineData(StatusCodes.Status429TooManyRequests)]
    public async Task InvokeAsync_AgentApiPathNon405_LeavesStatusUnchanged(int status)
    {
        var context = NewContext("GET", AgentPath);

        await CreateMiddleware(ctx =>
        {
            ctx.Response.StatusCode = status;
            return Task.CompletedTask;
        }).InvokeAsync(context);

        Assert.Equal(status, context.Response.StatusCode);
    }

    [Fact]
    public void Program_UsesAgentApiMethodHidingBeforeRouting()
    {
        // Why: routing decides 405 in UseRouting and writes it from the endpoint middleware; the rewrite only sees it
        // when it wraps both.
        var programText = File.ReadAllText(Path.Combine(GetRepoRoot(), "DeckFlow.Web", "Program.cs"));

        var hiding = programText.IndexOf("app.UseAgentApiMethodHiding();", StringComparison.Ordinal);
        var routing = programText.IndexOf("app.UseRouting();", StringComparison.Ordinal);

        Assert.True(hiding >= 0, "Program.cs does not call UseAgentApiMethodHiding.");
        Assert.True(hiding < routing, "UseAgentApiMethodHiding must run before UseRouting.");
    }

    private static AgentApiMethodNotAllowedMiddleware CreateMiddleware(RequestDelegate next) => new(next);

    private static Task MethodNotAllowed(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
        context.Response.Headers.Allow = "GET";
        return Task.CompletedTask;
    }

    private static DefaultHttpContext NewContext(string method, string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        return context;
    }

    private static string GetRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "DeckFlow.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate the repository root from the current test base directory.");
    }
}
