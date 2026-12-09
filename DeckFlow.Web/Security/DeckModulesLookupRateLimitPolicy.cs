using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace DeckFlow.Web.Security;

/// <summary>Applies the Deck Modules lookup limits and handles only this policy's rejections.</summary>
internal sealed class DeckModulesLookupRateLimitPolicy(bool isDevelopment) : IRateLimiterPolicy<string>
{
    /// <inheritdoc />
    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected { get; } = DeckModulesLookupRateLimit.WriteRejectionAsync;

    /// <inheritdoc />
    public RateLimitPartition<string> GetPartition(HttpContext httpContext)
    {
        return DeckModulesLookupRateLimit.CreatePartition(httpContext, isDevelopment);
    }
}
