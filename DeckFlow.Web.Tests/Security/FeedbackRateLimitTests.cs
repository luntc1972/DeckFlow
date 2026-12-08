using DeckFlow.Web;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace DeckFlow.Web.Tests.Security;

public sealed class FeedbackRateLimitTests
{
    [Fact]
    public void CreateFeedbackPartition_CrossOrigin_ReturnsNoLimiter()
    {
        var context = CreateContext();
        context.Request.Headers.Origin = "https://other.test";

        var partition = Program.CreateFeedbackPartition(context);

        Assert.Equal("feedback:cross-origin", partition.PartitionKey);
        using var limiter = partition.Factory(partition.PartitionKey);
        using var lease = limiter.AttemptAcquire(6);
        Assert.True(lease.IsAcquired);
    }

    [Theory]
    [InlineData("https://deckflow.test")]
    [InlineData(null)]
    public void CreateFeedbackPartition_AllowedOrigin_ReturnsClientLimiter(string? origin)
    {
        var context = CreateContext();
        if (origin is not null)
        {
            context.Request.Headers.Origin = origin;
        }

        var partition = Program.CreateFeedbackPartition(context);

        Assert.Equal("feedback:2001:db8:abcd:1234::/64", partition.PartitionKey);
        using var limiter = partition.Factory(partition.PartitionKey);
        using var first = limiter.AttemptAcquire(5);
        using var next = limiter.AttemptAcquire();
        Assert.True(first.IsAcquired);
        Assert.False(next.IsAcquired);
    }

    private static DefaultHttpContext CreateContext()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("deckflow.test");
        context.Request.Headers["CF-Connecting-IP"] = "2001:db8:abcd:1234::1";
        return context;
    }
}
