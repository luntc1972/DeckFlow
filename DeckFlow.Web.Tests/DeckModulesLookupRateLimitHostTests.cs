using System.Net;
using System.Text;
using System.Text.Json;
using DeckFlow.Web.Security;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Web.Tests.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using DeckFlow.Core.Integration;

namespace DeckFlow.Web.Tests;

[Collection("AdminEnvSerial")]
public sealed class DeckModulesLookupRateLimitHostTests
{
    [Fact]
    public async Task CompileRateLimit_OneClientFloods_ThirtyFirstIsRejectedAndOtherClientIsNot()
    {
        await WithHostAsync(async client =>
        {
            for (var i = 0; i < DeckModulesLookupRateLimit.PermitLimit; i++)
            {
                using var response = await PostAsync(client, "/deck-modules/compile", "203.0.113.10");
                Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
            }

            using var rejected = await PostAsync(client, "/deck-modules/compile", "203.0.113.10");
            Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
            Assert.Equal("application/json", rejected.Content.Headers.ContentType?.MediaType);
            using var body = JsonDocument.Parse(await rejected.Content.ReadAsStringAsync());
            Assert.Equal(DeckModulesLookupRateLimit.RejectionMessage, body.RootElement.GetProperty("message").GetString());
            Assert.True(int.TryParse(rejected.Headers.GetValues("Retry-After").Single(), out var seconds));
            Assert.True(seconds >= 1);

            using var other = await PostAsync(client, "/deck-modules/compile", "203.0.113.20");
            Assert.NotEqual(HttpStatusCode.TooManyRequests, other.StatusCode);
        });
    }

    [Fact]
    public async Task CompileRateLimit_CrossOriginFlood_DoesNotConsumeSameOriginPermits()
    {
        await WithHostAsync(async client =>
        {
            for (var i = 0; i <= DeckModulesLookupRateLimit.PermitLimit; i++)
            {
                using var response = await PostAsync(client, "/deck-modules/compile", "203.0.113.10", "https://example.invalid");
                Assert.True(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.UnsupportedMediaType,
                    $"Expected rejection of cross-origin request, got {response.StatusCode}");
            }

            using var sameOrigin = await PostAsync(client, "/deck-modules/compile", "203.0.113.10", client.BaseAddress!.GetLeftPart(UriPartial.Authority));
            Assert.NotEqual(HttpStatusCode.TooManyRequests, sameOrigin.StatusCode);
        });
    }

    [Fact]
    public async Task ExportRateLimit_AfterThirtyCompiles_ExportFromSameClientIsRejected()
    {
        await WithHostAsync(async client =>
        {
            for (var i = 0; i < DeckModulesLookupRateLimit.PermitLimit; i++)
            {
                using var response = await PostAsync(client, "/deck-modules/compile", "203.0.113.10");
                Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
            }

            using var rejected = await PostAsync(client, "/deck-modules/export", "203.0.113.10");
            Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        });
    }

    [Fact]
    public async Task FeedbackRateLimit_Rejected_DoesNotGetDeckModulesJson()
    {
        await WithHostAsync(async client =>
        {
            for (var i = 0; i < 5; i++)
            {
                using var response = await PostAsync(client, "/Feedback", "203.0.113.10");
                Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
            }

            using var rejected = await PostAsync(client, "/Feedback", "203.0.113.10");
            Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
            Assert.NotEqual("application/json", rejected.Content.Headers.ContentType?.MediaType);
            Assert.DoesNotContain(DeckModulesLookupRateLimit.RejectionMessage, await rejected.Content.ReadAsStringAsync());
        });
    }

    [Fact]
    public async Task FeedbackRateLimit_CrossOrigin_DoesNotConsumeClientQuota()
    {
        await WithHostAsync(async client =>
        {
            for (var i = 0; i < 6; i++)
            {
                using var response = await PostAsync(client, "/Feedback", "203.0.113.10", "https://other.test");
                Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
            }

            using var sameOrigin = await PostAsync(client, "/Feedback", "203.0.113.10", client.BaseAddress!.GetLeftPart(UriPartial.Authority));
            Assert.NotEqual(HttpStatusCode.TooManyRequests, sameOrigin.StatusCode);
        });
    }

    private static async Task WithHostAsync(Func<HttpClient, Task> test)
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), $"deck-modules-rate-limit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);
        using var providerScope = EnvScope.Clear("DECKFLOW_DATABASE_PROVIDER");
        using var connectionScope = EnvScope.Clear("DECKFLOW_DATABASE_CONNECTION_STRING");
        using var dataDirectoryScope = EnvScope.Set("MTG_DATA_DIR", tempDirectory);
        using var lookupScope = EnvScope.Set("DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP", "false");
        var app = Program.BuildApp(new[] { "--urls", "http://127.0.0.1:0" });
        try
        {
            await app.StartAsync();
            await app.Services.GetRequiredService<IFeatureFlagStore>().SetEnabledAsync("tool.deck-modules.enabled", true);
            await app.Services.GetRequiredService<IFeatureFlagCache>().ReloadAsync();
            using var client = new HttpClient
            {
                BaseAddress = new Uri(app.Urls.First()),
                Timeout = TimeSpan.FromSeconds(15),
            };
            await test(client);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
            SqliteConnection.ClearAllPools();
            // Why: SQLite file handles on Windows can outlive the pool clear.
            try
            {
                Directory.Delete(tempDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string ip, string? origin = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("CF-Connecting-IP", ip);
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        return await client.SendAsync(request);
    }
}
