using Microsoft.AspNetCore.Builder;

namespace DeckFlow.Web.Infrastructure;

/// <summary>
/// Application builder extensions for hiding agent API routes from wrong-verb probes.
/// </summary>
public static class AgentApiMethodHidingApplicationBuilderExtensions
{
    /// <summary>
    /// Adds <see cref="AgentApiMethodNotAllowedMiddleware"/>. Call before <c>UseRouting</c> so it wraps the 405 endpoint.
    /// </summary>
    /// <param name="app">Application builder to configure.</param>
    /// <returns>The same application builder so middleware registration can continue.</returns>
    public static IApplicationBuilder UseAgentApiMethodHiding(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseMiddleware<AgentApiMethodNotAllowedMiddleware>();
    }
}
