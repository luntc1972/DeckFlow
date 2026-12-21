using DeckFlow.Core.Integration.CategoryKnowledgeApi;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Web.Infrastructure;

/// <summary>
/// Restricts an action to callers presenting the owner's agent key; every other request gets a plain 404
/// so the route stays invisible.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class AgentApiKeyGateAttribute : Attribute, IAsyncAuthorizationFilter
{
    /// <summary>
    /// Request header that carries the agent key.
    /// </summary>
    public const string HeaderName = CategoryKnowledgeApiProtocol.AgentKeyHeaderName;

    /// <summary>
    /// Configuration key (environment variable) holding the expected agent key.
    /// </summary>
    public const string EnvVarName = CategoryKnowledgeApiProtocol.AgentKeyEnvVarName;

    private enum RejectReason
    {
        Unset,
        Missing,
        Mismatch,
    }

    /// <summary>
    /// Rejects the request with 404 unless the header matches the configured key in constant time.
    /// </summary>
    /// <param name="context">Authorization context for the current request.</param>
    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var services = context.HttpContext.RequestServices;

        // Why: read per request so a rotated key takes effect without a restart.
        var expected = services.GetRequiredService<IConfiguration>()[EnvVarName];
        var reason = Evaluate(context.HttpContext.Request.Headers[HeaderName].ToString(), expected);
        if (reason is null)
        {
            return Task.CompletedTask;
        }

        // Why: never log the supplied or expected key, nor any derived form such as length.
        services.GetService<ILogger<AgentApiKeyGateAttribute>>()?
            .LogDebug("agent key rejected: {Reason}", reason.Value);
        context.Result = new NotFoundResult();
        return Task.CompletedTask;
    }

    private static RejectReason? Evaluate(string supplied, string? expected)
    {
        if (string.IsNullOrWhiteSpace(expected))
        {
            return RejectReason.Unset;
        }

        if (string.IsNullOrEmpty(supplied))
        {
            return RejectReason.Missing;
        }

        // Why: the CLI trims its copy and HTTP strips header whitespace, so a pasted trailing newline in the site's
        // setting must not lock the owner out. The supplied header is still compared exactly.
        return ConstantTimeText.Equals(supplied, expected.Trim()) ? null : RejectReason.Mismatch;
    }
}
