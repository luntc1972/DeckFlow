using System.Threading.RateLimiting;
using DeckFlow.Web.Infrastructure;
using DeckFlow.Web.Services.CategoryKnowledgeApi;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Xunit;

namespace DeckFlow.Web.Tests.Infrastructure;

public sealed class CategoryKnowledgeApiRateLimitTests
{
    [Fact]
    public async Task AgentPolicy_OnRejected_Sets404()
    {
        var policy = new CategoryKnowledgeAgentRateLimitPolicy();
        var httpContext = new DefaultHttpContext();
        httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        using var limiter = new ConcurrencyLimiter(new ConcurrencyLimiterOptions { PermitLimit = 1, QueueLimit = 0 });
        using var held = limiter.AttemptAcquire();
        using var rejected = limiter.AttemptAcquire();

        Assert.NotNull(policy.OnRejected);
        await policy.OnRejected!(new OnRejectedContext { HttpContext = httpContext, Lease = rejected }, CancellationToken.None);

        Assert.Equal(StatusCodes.Status404NotFound, httpContext.Response.StatusCode);
    }

    [Fact]
    public void AgentPolicy_GetPartition_UsesPrefixedClientIpAndConfiguredLimit()
    {
        var policy = new CategoryKnowledgeAgentRateLimitPolicy();
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers["CF-Connecting-IP"] = "203.0.113.9";

        var partition = policy.GetPartition(httpContext);
        using var limiter = partition.Factory(partition.PartitionKey);

        Assert.Equal("category-knowledge:203.0.113.9", partition.PartitionKey);
        Assert.Equal(CategoryKnowledgeApiLimits.PermitLimit, limiter.GetStatistics()?.CurrentAvailablePermits);
    }

    [Fact]
    public void FeedbackSubmitPolicy_RejectionStatus_Still429()
    {
        var options = new RateLimiterOptions();

        Program.ConfigureRateLimiter(options, isDevelopment: false);

        Assert.Equal(StatusCodes.Status429TooManyRequests, options.RejectionStatusCode);
        Assert.Null(options.OnRejected);
    }

    [Theory]
    [InlineData("feedback-submit")]
    [InlineData(CategoryKnowledgeAgentRateLimitPolicy.PolicyName)]
    public void ConfigureRateLimiter_RegistersPolicy(string policyName)
    {
        var options = new RateLimiterOptions();

        Program.ConfigureRateLimiter(options, isDevelopment: false);

        // Why: RateLimiterOptions exposes no policy lookup; a duplicate name throws, which proves registration.
        Assert.Throws<ArgumentException>(() => options.AddPolicy(policyName, _ => RateLimitPartition.GetNoLimiter("probe")));
    }
}
