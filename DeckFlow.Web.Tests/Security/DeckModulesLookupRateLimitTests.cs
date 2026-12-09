using System.Net;
using System.Text.Json;
using System.Threading.RateLimiting;
using DeckFlow.Web.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DerivePartitionKey_TwoIpv6AddressesSameSlash64_ReturnSameKey(bool useRemoteAddress)
    {
        var first = Ipv6PartitionKey("2001:db8:1:2::1", useRemoteAddress);
        var second = Ipv6PartitionKey("2001:db8:1:2:ffff::9", useRemoteAddress);

        Assert.Equal(first, second);
        Assert.Equal("deck-modules:2001:db8:1:2::/64", first);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DerivePartitionKey_Ipv6DifferentSlash64_ReturnDifferentKeys(bool useRemoteAddress)
    {
        Assert.NotEqual(Ipv6PartitionKey("2001:db8:1:2::1", useRemoteAddress),
            Ipv6PartitionKey("2001:db8:1:3::1", useRemoteAddress));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DerivePartitionKey_Ipv4MappedIpv6_UsesIpv4Key(bool useRemoteAddress)
    {
        Assert.Equal("deck-modules:203.0.113.5", Ipv6PartitionKey("::ffff:203.0.113.5", useRemoteAddress));
    }

    [Fact]
    public void DerivePartitionKey_UnparseableHeader_Unchanged()
    {
        Assert.Equal("deck-modules:invalid", DeckModulesLookupRateLimit.DerivePartitionKey(CreateContext("invalid"), isDevelopment: false));
    }

    private static string Ipv6PartitionKey(string address, bool useRemoteAddress)
    {
        var context = useRemoteAddress ? new DefaultHttpContext() : CreateContext(address);
        if (useRemoteAddress)
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(address);
        }

        return DeckModulesLookupRateLimit.DerivePartitionKey(context, isDevelopment: useRemoteAddress);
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

    [Fact]
    public async Task OnRejected_DeckModulesRequest_WritesRetryAfterAndJson()
    {
        IRateLimiterPolicy<string> policy = new DeckModulesLookupRateLimitPolicy(isDevelopment: false);
        var context = CreateContext("203.0.113.10");
        context.Request.Path = "/deck-modules";
        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        using var body = new MemoryStream();
        context.Response.Body = body;
        var partition = policy.GetPartition(context);
        using var limiter = partition.Factory(partition.PartitionKey);
        using var held = limiter.AttemptAcquire(DeckModulesLookupRateLimit.PermitLimit);
        using var rejected = limiter.AttemptAcquire();

        Assert.True(held.IsAcquired);
        Assert.False(rejected.IsAcquired);
        Assert.NotNull(policy.OnRejected);
        await policy.OnRejected!(new OnRejectedContext { HttpContext = context, Lease = rejected }, CancellationToken.None);

        Assert.Equal(StatusCodes.Status429TooManyRequests, context.Response.StatusCode);
        Assert.True(int.TryParse(context.Response.Headers.RetryAfter.ToString(), out var retryAfter));
        Assert.True(retryAfter > 0);
        body.Position = 0;
        using var json = await JsonDocument.ParseAsync(body);
        Assert.Equal(DeckModulesLookupRateLimit.RejectionMessage, json.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public void ConfigureRateLimiter_RegistersDeckModulesPolicy_DuplicateNameThrows()
    {
        var options = new RateLimiterOptions();
        Program.ConfigureRateLimiter(options, isDevelopment: false);

        // Why: RateLimiterOptions exposes no policy lookup; a duplicate name proves registration.
        Assert.Throws<ArgumentException>(() => options.AddPolicy(DeckModulesLookupRateLimit.PolicyName, _ => RateLimitPartition.GetNoLimiter("probe")));
    }

    private static DefaultHttpContext CreateContext(string ip)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["CF-Connecting-IP"] = ip;
        return context;
    }
}
