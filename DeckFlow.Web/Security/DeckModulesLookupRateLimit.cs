using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace DeckFlow.Web.Security;

/// <summary>Shared per-client lookup rate limit for Deck Modules.</summary>
internal static class DeckModulesLookupRateLimit
{
    /// <summary>Name of the shared Compile and Export policy.</summary>
    internal const string PolicyName = "deck-modules-lookup";

    /// <summary>Maximum requests per client per window.</summary>
    internal const int PermitLimit = 30;

    /// <summary>Duration of the fixed window.</summary>
    internal static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    /// <summary>Readable response message for rejected requests.</summary>
    internal const string RejectionMessage = "Too many Deck Modules requests. Wait a minute and try again.";

    /// <summary>Derives the partition key using the trusted client identity.</summary>
    internal static string DerivePartitionKey(HttpContext context, bool isDevelopment)
    {
        // Why: TD-04 and D-02 preserve the shared trusted identity. RemoteIpAddress is
        // client-controllable because KnownProxies is cleared, so only Development uses it.
        var clientIp = isDevelopment && string.IsNullOrWhiteSpace(context.Request.Headers["CF-Connecting-IP"].ToString())
            ? context.Connection.RemoteIpAddress?.ToString() ?? "unknown"
            : Program.DeriveCloudflareClientIp(context);

        return "deck-modules:" + NormalizeClientIp(clientIp);
    }

    private static string NormalizeClientIp(string clientIp)
    {
        if (!IPAddress.TryParse(clientIp, out var address) || address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return clientIp;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4().ToString();
        }

        // Why: group native IPv6 addresses by their network prefix, not interface identifier.
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }

    /// <summary>Creates a fixed-window partition with no request queue.</summary>
    internal static RateLimitPartition<string> CreatePartition(HttpContext context, bool isDevelopment)
    {
        // Why: the action returns 403 for cross-origin requests, so they do no upstream work.
        if (!SameOriginRequestValidator.IsValid(context.Request))
        {
            return RateLimitPartition.GetNoLimiter("deck-modules:cross-origin");
        }

        return RateLimitPartition.GetFixedWindowLimiter(
            DerivePartitionKey(context, isDevelopment),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = PermitLimit,
                Window = Window,
                QueueLimit = 0,
                AutoReplenishment = true,
            });
    }

    /// <summary>Writes a rejection response only for Deck Modules requests.</summary>
    internal static async ValueTask WriteRejectionAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        if (!context.HttpContext.Request.Path.StartsWithSegments("/deck-modules"))
        {
            return;
        }

        var response = context.HttpContext.Response;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            response.Headers.RetryAfter = Math.Max(1, Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        // Why: a JSON body prevents status-code-pages re-execution and lets the client request() helper show the message.
        await response.WriteAsJsonAsync(new { message = RejectionMessage }, cancellationToken);
    }
}
