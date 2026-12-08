using DeckFlow.Web.Services.CategoryKnowledgeApi;
using Microsoft.AspNetCore.Http;

namespace DeckFlow.Web.Infrastructure;

/// <summary>
/// Rewrites routing's 405 to a bare 404 under the keyed agent API, so a caller without the key cannot tell a real
/// route from a missing one by sending the wrong verb.
/// </summary>
public sealed class AgentApiMethodNotAllowedMiddleware
{
    private static readonly PathString AgentApiPrefix = new("/" + CategoryKnowledgeApiRoutes.Prefix);

    private readonly RequestDelegate _next;

    /// <summary>Creates the middleware.</summary>
    /// <param name="next">Next middleware in the pipeline.</param>
    public AgentApiMethodNotAllowedMiddleware(RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(next);
        _next = next;
    }

    /// <summary>Runs the rest of the pipeline, then hides a 405 on an agent API path.</summary>
    /// <param name="context">Current HTTP context.</param>
    public async Task InvokeAsync(HttpContext context)
    {
        await _next(context);

        // Why: routing's 405 endpoint only sets the status and Allow header, so the response has not started yet.
        // The Allow header would list the route's verbs, which is the same leak as the status code.
        if (context.Response.StatusCode == StatusCodes.Status405MethodNotAllowed
            && !context.Response.HasStarted
            && context.Request.Path.StartsWithSegments(AgentApiPrefix, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.Headers.Remove("Allow");
        }
    }
}
