using System.Net;
using System.Threading.RateLimiting;
using DeckFlow.Web.Security;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace DeckFlow.Web.Tests.Security;

public sealed class DeckModulesLookupRateLimitTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DerivePartitionKey_CfHeaderPresent_UsesHeaderAndIgnoresForwardedFor(bool isDevelopment)
    {
        var context = CreateContext("10.20.30.40");
        context.Request.Headers["X-Forwarded-For"] = "1.2.3.4";
        context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.1");

        Assert.Equal("deck-modules:10.20.30.40", DeckModulesLookupRateLimit.DerivePartitionKey(context, isDevelopment));
    }

    [Fact]
    public void DerivePartitionKey_HeaderMissingInDevelopment_UsesRemoteIpAddress()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Forwarded-For"] = "1.2.3.4";
        context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.1");

        Assert.Equal("deck-modules:10.0.0.1", DeckModulesLookupRateLimit.DerivePartitionKey(context, isDevelopment: true));
    }

    [Fact]
    public void DerivePartitionKey_HeaderMissingOutsideDevelopment_UsesUnknownBucket()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Forwarded-For"] = "1.2.3.4";
        context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.1");

        Assert.Equal("deck-modules:unknown", DeckModulesLookupRateLimit.DerivePartitionKey(context, isDevelopment: false));
    }

    [Fact]
    public void DerivePartitionKey_HeaderMissingAndNoRemoteIpInDevelopment_UsesUnknownBucket()
    {
        var context = new DefaultHttpContext();

        Assert.Equal("deck-modules:unknown", DeckModulesLookupRateLimit.DerivePartitionKey(context, isDevelopment: true));
    }

    [Fact]
    public void CreatePartition_CrossOrigin_UsesSeparateUnlimitedPartition()
    {
        var context = CreateContext("203.0.113.10");
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("deckflow.gg");
        context.Request.Headers.Origin = "https://example.invalid";

        var partition = DeckModulesLookupRateLimit.CreatePartition(context, isDevelopment: false);

        Assert.Equal("deck-modules:cross-origin", partition.PartitionKey);
        using var limiter = partition.Factory(partition.PartitionKey);
        using var lease = limiter.AttemptAcquire(DeckModulesLookupRateLimit.PermitLimit + 1);
        Assert.True(lease.IsAcquired);
    }

    [Fact]
    public void CreatePartition_ParallelAcquiresFromOneClient_GrantExactlyPermitLimitAndOtherClientIsLeased()
    {
        using var limiter = PartitionedRateLimiter.Create<HttpContext, string>(
            context => DeckModulesLookupRateLimit.CreatePartition(context, isDevelopment: false));
        var acquired = 0;

        Parallel.For(0, 2 * DeckModulesLookupRateLimit.PermitLimit, _ =>
        {
            using var lease = limiter.AttemptAcquire(CreateContext("203.0.113.10"));
            if (lease.IsAcquired)
            {
                Interlocked.Increment(ref acquired);
            }
        });

        Assert.Equal(DeckModulesLookupRateLimit.PermitLimit, acquired);
        using var otherClient = limiter.AttemptAcquire(CreateContext("203.0.113.20"));
        Assert.True(otherClient.IsAcquired);
    }

    private static DefaultHttpContext CreateContext(string ip)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["CF-Connecting-IP"] = ip;
        return context;
    }
}
