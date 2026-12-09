using System.Threading.RateLimiting;
using DeckFlow.Web.Services.CategoryKnowledgeApi;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;

namespace DeckFlow.Web.Infrastructure;

/// <summary>
/// Fixed-window rate limit for the keyed category knowledge API. Rejections return 404, not the
/// global 429, so a limited caller cannot tell the route exists.
/// </summary>
public sealed class CategoryKnowledgeAgentRateLimitPolicy : IRateLimiterPolicy<string>
{
    /// <summary>Policy name used with <c>EnableRateLimiting</c>.</summary>
    public const string PolicyName = "category-knowledge-agent";

    /// <inheritdoc />
    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected { get; } = static (context, _) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
        return ValueTask.CompletedTask;
    };

    /// <inheritdoc />
    public RateLimitPartition<string> GetPartition(HttpContext httpContext)
        => RateLimitPartition.GetFixedWindowLimiter(
            DerivePartitionKey(httpContext),
            static _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = CategoryKnowledgeApiLimits.PermitLimit,
                Window = CategoryKnowledgeApiLimits.Window,
                QueueLimit = CategoryKnowledgeApiLimits.QueueLimit,
                AutoReplenishment = true,
            });

    // Why: same Cloudflare client-IP derivation as the feedback and admin buckets, with its own namespace.
    internal static string DerivePartitionKey(HttpContext context)
        => "category-knowledge:" + Program.DeriveCloudflareClientIp(context);
}
