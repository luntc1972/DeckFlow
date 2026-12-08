using System.Net;
using System.Net.Http.Headers;
using System.Text;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Proves retired knowledge-base and creator routes remain absent from the real web host.
/// </summary>
[Collection("AdminEnvSerial")]
public sealed class KbRemovalRoutesTests
{
    [Theory]
    [InlineData("/content-kb")]
    [InlineData("/content-kb/00000000-0000-0000-0000-000000000001")]
    [InlineData("/Admin/ContentKb")]
    [InlineData("/Admin/api/contentkb/deployed-body-hash")]
    [InlineData("/Admin/CreatorStyle")]
    [InlineData("/Admin/CreatorProfile")]
    [InlineData("/Admin/YoutubeExport")]
    public async Task RemovedRoutes_ThroughRealHost_Return404(string path)
    {
        using var authScope = EnvScope.Set("FEEDBACK_ADMIN_USER", "admin", "FEEDBACK_ADMIN_PASSWORD", "secret");
        using var dataDirectory = new RealHostDataDirectory();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var app = Program.BuildApp(new[] { "--urls", "http://127.0.0.1:0" });
        try
        {
            // A stale persisted override must not restore retired endpoints.
            var flags = app.Services.GetRequiredService<IFeatureFlagStore>();
            await flags.SetEnabledAsync("tool.knowledge-base.enabled", true, cancellation.Token);
            await app.StartAsync(cancellation.Token);
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()), Timeout = TimeSpan.FromSeconds(15) };
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            if (path.StartsWith("/Admin/", StringComparison.Ordinal))
            {
                var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes("admin:secret"));
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic", encoded);
            }

            using var response = await client.SendAsync(request, cancellation.Token);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        finally
        {
            await app.StopAsync(CancellationToken.None);
            await app.DisposeAsync();
        }
    }
}
