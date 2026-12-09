using DeckFlow.Web.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Web.Tests.Infrastructure;

public sealed class AgentApiKeyGateAttributeTests
{
    [Fact]
    public async Task OnAuthorizationAsync_UnsetEnvKey_Returns404()
    {
        var context = CreateContext(expectedKey: null, suppliedKey: "k1");

        await new AgentApiKeyGateAttribute().OnAuthorizationAsync(context);

        Assert.IsType<NotFoundResult>(context.Result);
    }

    [Fact]
    public async Task OnAuthorizationAsync_WhitespaceEnvKey_Returns404()
    {
        var context = CreateContext(expectedKey: "   ", suppliedKey: "   ");

        await new AgentApiKeyGateAttribute().OnAuthorizationAsync(context);

        Assert.IsType<NotFoundResult>(context.Result);
    }

    [Fact]
    public async Task OnAuthorizationAsync_MissingHeader_Returns404()
    {
        var context = CreateContext(expectedKey: "k1", suppliedKey: null);

        await new AgentApiKeyGateAttribute().OnAuthorizationAsync(context);

        Assert.IsType<NotFoundResult>(context.Result);
    }

    [Fact]
    public async Task OnAuthorizationAsync_WrongKey_Returns404()
    {
        var context = CreateContext(expectedKey: "k1", suppliedKey: "k2");

        await new AgentApiKeyGateAttribute().OnAuthorizationAsync(context);

        Assert.IsType<NotFoundResult>(context.Result);
    }

    [Fact]
    public async Task OnAuthorizationAsync_KeyWithTrailingSpace_Returns404()
    {
        var context = CreateContext(expectedKey: "k1", suppliedKey: "k1 ");

        await new AgentApiKeyGateAttribute().OnAuthorizationAsync(context);

        Assert.IsType<NotFoundResult>(context.Result);
    }

    [Theory]
    [InlineData("k1\n")]
    [InlineData(" k1 ")]
    public async Task OnAuthorizationAsync_EnvKeyWithSurroundingWhitespace_AcceptsTrimmedHeader(string configured)
    {
        // Why: the CLI trims its copy of the key and HTTP strips header whitespace, so the site must trim its copy too.
        var context = CreateContext(expectedKey: configured, suppliedKey: "k1");

        await new AgentApiKeyGateAttribute().OnAuthorizationAsync(context);

        Assert.Null(context.Result);
    }

    [Fact]
    public async Task OnAuthorizationAsync_CorrectKey_LeavesResultNull()
    {
        var context = CreateContext(expectedKey: "k1", suppliedKey: "k1");

        await new AgentApiKeyGateAttribute().OnAuthorizationAsync(context);

        Assert.Null(context.Result);
    }

    private static AuthorizationFilterContext CreateContext(string? expectedKey, string? suppliedKey)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [AgentApiKeyGateAttribute.EnvVarName] = expectedKey,
            })
            .Build();

        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddLogging()
            .BuildServiceProvider();

        var httpContext = new DefaultHttpContext { RequestServices = services };
        if (suppliedKey is not null)
        {
            httpContext.Request.Headers[AgentApiKeyGateAttribute.HeaderName] = suppliedKey;
        }

        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        return new AuthorizationFilterContext(actionContext, new List<IFilterMetadata>());
    }
}
