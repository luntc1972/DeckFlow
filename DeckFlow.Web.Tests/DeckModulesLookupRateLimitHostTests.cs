using System.Net;
using System.Text;
using System.Text.Json;
using DeckFlow.Web.Security;
using DeckFlow.Web.Tests.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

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

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string ip)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("CF-Connecting-IP", ip);
        return await client.SendAsync(request);
    }
}
