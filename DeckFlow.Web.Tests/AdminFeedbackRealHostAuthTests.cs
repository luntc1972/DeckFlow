using System.Net;
using System.Net.Http.Headers;
using System.Text;
using DeckFlow.Web.Tests.Infrastructure;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Verifies the real application pipeline protects and renders the admin feedback page.</summary>
[Collection("AdminEnvSerial")]
public sealed class AdminFeedbackRealHostAuthTests
{
    private const string FeedbackPath = "/Admin/Feedback";

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("secret", HttpStatusCode.OK)]
    [InlineData("wrong", HttpStatusCode.Unauthorized)]
    public async Task FeedbackPath_ThroughRealHost_EnforcesBasicAuth(string? password, HttpStatusCode expectedStatus)
    {
        using var _ = EnvScope.Set("FEEDBACK_ADMIN_USER", "admin", "FEEDBACK_ADMIN_PASSWORD", "secret");
        using var dataDirectory = new RealHostDataDirectory();
        var app = Program.BuildApp(new[] { "--urls", "http://127.0.0.1:0" });
        try
        {
            await app.StartAsync();

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            using var request = new HttpRequestMessage(HttpMethod.Get, FeedbackPath);
            if (password is not null)
            {
                var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes($"admin:{password}"));
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic", encoded);
            }

            using var response = await client.SendAsync(request);
            Assert.Equal(expectedStatus, response.StatusCode);
            if (expectedStatus == HttpStatusCode.Unauthorized)
            {
                Assert.Contains(response.Headers.WwwAuthenticate, challenge => challenge.Scheme == "Basic");
            }
            else
            {
                var body = await response.Content.ReadAsStringAsync();
                Assert.Contains("id=\"typeSelect\"", body, StringComparison.Ordinal);
            }
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
